using System.Threading.Channels;
using Microsoft.Extensions.Options;
using NeuroLearn.Application;
using NeuroLearn.Infrastructure;

namespace NeuroLearn.API;

// Accept every valid address before doing any account or provider I/O. Transport latency and
// delivery failures must not distinguish an eligible account from an unknown address.
public sealed class PasswordRecovery(IServiceScopeFactory scopes, IEmailSender email, IOptions<EmailOptions> options,
    ILogger<PasswordRecovery> logger) : BackgroundService
{
    private readonly Channel<(string Email, string Page)> pending = Channel.CreateBounded<(string, string)>(32);

    public void Request(string address)
    {
        if (!email.IsConfigured || !options.Value.TryResetPage(out var page))
            throw new RequestProblem(503, "Password reset email delivery is not configured");
        if (!pending.Writer.TryWrite((address, page)))
            throw new RequestProblem(503, "Password reset is temporarily busy. Try again shortly.");
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Parallel.ForEachAsync(pending.Reader.ReadAllAsync(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = stoppingToken },
            async (request, ct) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<Sessions>().SendPasswordReset(request.Email, request.Page, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    logger.LogError("Password reset processing failed ({ErrorType}).", error.GetType().Name);
                }
            });
}
