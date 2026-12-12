using Hangfire.Client;

namespace BookActivity.Api;

// Store the trigger source with the queued job, which may execute on another API instance.
internal sealed class DashboardImportTrigger(IHttpContextAccessor accessor) : IClientFilter
{
    public const string Parameter = "OpenLibraryManualTrigger";

    public void OnCreating(CreatingContext context)
    {
        if (context.Job.Type == typeof(OpenLibraryWorker) &&
            accessor.HttpContext?.Items[Parameter] is true)
        {
            context.SetJobParameter(Parameter, true);
        }
    }

    public void OnCreated(CreatedContext context)
    {
    }
}
