using System.Buffers.Binary;
using Microsoft.EntityFrameworkCore;
using NeuroLearn.Application;
using NeuroLearn.Domain;

namespace NeuroLearn.Infrastructure;

/// <summary>
/// Profile picture storage. Bytes live in PostgreSQL (<see cref="FileBlob"/>) so avatars survive restarts and
/// redeploys on hosts without a persistent disk. Validation is content-based (magic bytes + parsed dimensions),
/// never based on the client-supplied filename or Content-Type: SVG, HTML, scripts and executables are rejected.
/// </summary>
public sealed class ProfileAvatars(LearningDb db, IPrivateFiles files, TimeProvider clock)
{
    public const long MaxBytes = 2 * 1024 * 1024;
    public const int MinDimension = 16;
    public const int MaxDimension = 4096;

    public sealed record AvatarImage(string ContentType, int Width, int Height);

    public async Task<Guid> UploadAsync(Guid owner, Stream data, CancellationToken ct)
    {
        await using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await data.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes) throw RequestProblem.Invalid("Profile pictures must be 2 MB or smaller.");
            buffer.Write(chunk, 0, read);
        }
        if (buffer.Length == 0) throw RequestProblem.Invalid("Choose an image file to upload.");
        var bytes = buffer.ToArray();
        if (Validate(bytes) is null) throw RequestProblem.Invalid("Upload a valid, non-animated PNG, JPEG or WebP image between 16 and 4096 pixels per side.");
        buffer.Position = 0;
        await using var transaction = await db.LockOwner(owner, ct);
        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.UserId == owner, ct) ?? throw RequestProblem.Missing();
        var previous = profile.AvatarKey;
        var key = Guid.NewGuid();
        await files.StoreAsync(key, buffer, ct);
        profile.AvatarKey = key;
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == owner, ct);
        if (user is not null) user.UpdatedAt = clock.GetUtcNow();
        db.Audit.Add(new() { OwnerId = owner, Action = "profile.avatarUpdated" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (previous is { } old && old != key)
        {
            try { await files.DeleteAsync(old, ct); } catch (Exception) { /* orphan cleanup is best-effort */ }
        }
        return key;
    }

    public Task<Guid?> AvatarKeyAsync(Guid userId, CancellationToken ct) =>
        db.Profiles.AsNoTracking().Where(p => p.UserId == userId).Select(p => p.AvatarKey).SingleOrDefaultAsync(ct);

    public async Task RemoveAsync(Guid owner, CancellationToken ct)
    {
        await using var transaction = await db.LockOwner(owner, ct);
        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.UserId == owner, ct) ?? throw RequestProblem.Missing();
        var previous = profile.AvatarKey;
        if (previous is null) { await transaction.CommitAsync(ct); return; }
        profile.AvatarKey = null;
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == owner, ct);
        if (user is not null) user.UpdatedAt = clock.GetUtcNow();
        db.Audit.Add(new() { OwnerId = owner, Action = "profile.avatarRemoved" });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        try { await files.DeleteAsync(previous.Value, ct); } catch (Exception) { /* orphan cleanup is best-effort */ }
    }

    public async Task<(Stream Stream, string ContentType)> OpenAsync(Guid key, CancellationToken ct)
    {
        Stream stream;
        try { stream = await files.OpenAsync(key, ct); }
        catch (FileNotFoundException) { throw RequestProblem.Missing(); }
        try
        {
            var header = new byte[12];
            if (await stream.ReadAtLeastAsync(header, header.Length, false, ct) < header.Length || Detect(header) is not { } contentType)
                throw RequestProblem.Missing();
            stream.Position = 0;
            return (stream, contentType);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>Returns content type and dimensions when the bytes are a supported raster image within bounds.</summary>
    public static AvatarImage? Validate(byte[] data)
    {
        if (data.Length > MaxBytes) return null;
        var contentType = Detect(data);
        if (contentType is null) return null;
        var dimensions = contentType switch
        {
            "image/png" => Png(data),
            "image/jpeg" => Jpeg(data),
            "image/webp" => WebP(data),
            _ => null,
        };
        if (dimensions is not { } d || d.Width < MinDimension || d.Height < MinDimension || d.Width > MaxDimension || d.Height > MaxDimension) return null;
        return new AvatarImage(contentType, d.Width, d.Height);
    }

    private static string? Detect(byte[] data)
    {
        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            return "image/png";
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "image/jpeg";
        if (data.Length >= 12 && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
            data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P') return "image/webp";
        return null;
    }

    private static (int Width, int Height)? Png(ReadOnlySpan<byte> data)
    {
        if (data.Length < 57 || BinaryPrimitives.ReadInt32BigEndian(data[8..]) != 13 ||
            !data[12..16].SequenceEqual("IHDR"u8) || data[26] != 0 || data[27] != 0 || data[28] > 1) return null;
        var validDepth = data[25] switch
        {
            0 => data[24] is 1 or 2 or 4 or 8 or 16,
            3 => data[24] is 1 or 2 or 4 or 8,
            2 or 4 or 6 => data[24] is 8 or 16,
            _ => false,
        };
        if (!validDepth) return null;
        var width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        var payload = 0;
        for (var offset = 8; offset <= data.Length - 12;)
        {
            var chunk = data[offset..];
            var size = BinaryPrimitives.ReadInt32BigEndian(chunk);
            if (size < 0 || size > chunk.Length - 12) return null;
            var type = chunk[4..8];
            if ((offset != 8 && type.SequenceEqual("IHDR"u8)) || type.SequenceEqual("acTL"u8)) return null;
            uint crc = uint.MaxValue;
            foreach (var value in chunk.Slice(4, size + 4))
            {
                crc ^= value;
                for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(chunk[(size + 8)..])) return null;
            if (type.SequenceEqual("IDAT"u8)) payload += size;
            if (type.SequenceEqual("IEND"u8)) return size == 0 && chunk.Length == 12 && payload > 6 ? (width, height) : null;
            offset += size + 12;
        }
        return null;
    }

    private static (int Width, int Height)? Jpeg(byte[] data)
    {
        var i = 2;
        (int Width, int Height)? frame = null;
        var inScan = false;
        var hasPayload = false;
        while (i < data.Length)
        {
            if (data[i] != 0xFF)
            {
                if (!inScan) return null;
                hasPayload = true;
                i++;
                continue;
            }
            while (i < data.Length && data[i] == 0xFF) i++;
            if (i >= data.Length) return null;
            var marker = data[i++];
            if (inScan && marker is 0x00 or >= 0xD0 and <= 0xD7) continue;
            if (marker == 0xD9) return hasPayload && i == data.Length ? frame : null;
            if (marker is 0x00 or 0xD8 or 0xDC or >= 0xD0 and <= 0xD7) return null;
            inScan = false;
            if (i + 1 >= data.Length) return null;
            var length = (data[i] << 8) | data[i + 1];
            if (length < 2 || i + length > data.Length) return null;
            var isSof = marker is >= 0xC0 and <= 0xCF && marker is not 0xC4 and not 0xC8 and not 0xCC;
            if (isSof)
            {
                if (frame.HasValue || length < 11 || length != 8 + 3 * data[i + 7]) return null;
                var height = (data[i + 3] << 8) | data[i + 4];
                var width = (data[i + 5] << 8) | data[i + 6];
                frame = (width, height);
            }
            if (marker == 0xDA)
            {
                if (!frame.HasValue || length < 8 || length != 6 + 2 * data[i + 2]) return null;
                inScan = true;
            }
            i += length;
        }
        return null;
    }

    private static (int Width, int Height)? WebP(ReadOnlySpan<byte> data)
    {
        if (BinaryPrimitives.ReadInt32LittleEndian(data[4..]) != data.Length - 8) return null;
        (int Width, int Height)? canvas = null, frame = null;
        for (var offset = 12; offset < data.Length;)
        {
            var chunk = data[offset..];
            if (chunk.Length < 8) return null;
            var size = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
            if (size < 0 || size > chunk.Length - 8 - (size & 1)) return null;
            var body = chunk.Slice(8, size);
            var type = chunk[..4];
            if (type.SequenceEqual("VP8X"u8))
            {
                if (offset != 12 || size != 10 || (body[0] & 2) != 0) return null;
                canvas = (1 + (body[4] | body[5] << 8 | body[6] << 16), 1 + (body[7] | body[8] << 8 | body[9] << 16));
            }
            else if (type.SequenceEqual("VP8 "u8))
            {
                if (frame.HasValue || size <= 10 || (body[0] & 1) != 0 || body[3] != 0x9D || body[4] != 1 || body[5] != 0x2A) return null;
                frame = (BinaryPrimitives.ReadUInt16LittleEndian(body[6..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(body[8..]) & 0x3FFF);
            }
            else if (type.SequenceEqual("VP8L"u8))
            {
                if (frame.HasValue || size <= 5 || body[0] != 0x2F || (body[4] & 0xE0) != 0) return null;
                var bits = BinaryPrimitives.ReadInt32LittleEndian(body[1..]);
                frame = ((bits & 0x3FFF) + 1, ((bits >> 14) & 0x3FFF) + 1);
            }
            else if (offset == 12 || type.SequenceEqual("ANIM"u8) || type.SequenceEqual("ANMF"u8)) return null;
            offset += 8 + size + (size & 1);
        }
        return canvas.HasValue && canvas != frame ? null : frame;
    }
}
