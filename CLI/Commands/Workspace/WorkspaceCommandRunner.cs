using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Services.Repositories;
using Services.Workspaces;

namespace CLI.Commands.Workspace;

internal static class WorkspaceCommandRunner
{
    public static DateOnly ParseDate(string? value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        ? date : throw new ArgumentException("--date must use YYYY-MM-DD.");

    public static async Task<int> RunAsync(Func<WorkspaceOperations, IServiceProvider, CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        try
        {
            using var host = Program.CreateHost();
            await host.StartAsync(cancellationToken);

            using var linked = Program.LinkCancellation(host, cancellationToken);
            await using var scope = host.Services.CreateAsyncScope();

            var services = scope.ServiceProvider;

            var operations = new WorkspaceOperations(services.GetRequiredService<IWorkspaceRepository>(), services.GetRequiredService<IWorkspaceService>());
            await action(operations, services, linked.Token);

            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Operation cancelled.");

            return 2;
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);

            return 1;
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine(exception.Message);

            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Workspace operation failed: {CliError.SafeError(exception)}");

            return 1;
        }
    }
}
