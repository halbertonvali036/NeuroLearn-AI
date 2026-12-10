using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;

namespace NeuroLearn.Infrastructure;

public sealed class FileOptions
{
    public string Root { get; set; } = "private-uploads";
}

public sealed class PrivateFiles(IOptions<FileOptions> options, ILogger<PrivateFiles> logger) : IPrivateFiles
{
    private readonly string root = Path.GetFullPath(options.Value.Root);

    public async Task StoreAsync(Guid key, Stream data, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        var temporary = Path.Combine(root, $"{key:N}.part");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptionsForWrite))
                await data.CopyToAsync(file, cancellationToken);
            File.Move(temporary, PathFor(key));
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    public Stream Open(Guid key) => new FileStream(PathFor(key), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
        64 * 1024, System.IO.FileOptions.Asynchronous | System.IO.FileOptions.SequentialScan);

    public void Delete(Guid key)
    {
        try { File.Delete(PathFor(key)); }
        catch (IOException) { logger.LogWarning("Private file deletion failed and requires storage cleanup."); throw; }
    }

    private const System.IO.FileOptions FileOptionsForWrite = System.IO.FileOptions.Asynchronous | System.IO.FileOptions.SequentialScan;
    private string PathFor(Guid key) => Path.Combine(root, $"{key:N}.bin");
}
