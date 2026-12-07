using System.ComponentModel.Composition;
using Allertrail.Services;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Allertrail.ScheduledTasks;

/// <summary>
/// Jellyfin dashboard task that inventories movies and series for local trailer files.
/// </summary>
[Export(typeof(IScheduledTask))]
public sealed class TrailerLibraryScanTask(
    ILibraryManager libraryManager,
    ILogger<TrailerLibraryScanTask> logger) : IScheduledTask
{
    public string Name => "Allertrail library trailer scan";

    public string Key => "AllertrailLibraryTrailerScan";

    public string Description => "Checks indexed movies and series for local trailer files. This scan is read-only.";

    public string Category => "Allertrail";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var configuration = Plugin.Instance?.Configuration;
        if (configuration is null || !configuration.Enabled)
        {
            logger.LogInformation("Allertrail scan skipped because the plugin is disabled.");
            progress.Report(100);
            return Task.CompletedTask;
        }

        progress.Report(5);
        var scanner = new TrailerLibraryScanner(libraryManager);
        var result = scanner.Scan(configuration.IncludeMovies, configuration.IncludeSeries, cancellationToken);
        progress.Report(100);

        logger.LogInformation(
            "Allertrail inventory complete. Total: {Total}; movies: {Movies}; series: {Series}; with trailer: {WithTrailer}; missing trailer: {MissingTrailer}.",
            result.TotalItems,
            result.Movies,
            result.Series,
            result.ItemsWithTrailer,
            result.ItemsMissingTrailer);

        return Task.CompletedTask;
    }

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        var intervalHours = Math.Clamp(Plugin.Instance?.Configuration.ScanIntervalHours ?? 24, 1, 168);
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromHours(intervalHours).Ticks
        };
    }
}
