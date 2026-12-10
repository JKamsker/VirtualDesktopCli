using Spectre.Console;
using Spectre.Console.Cli;
using Vd.Cli.Common;

namespace Vd.Cli.Layouts;

/// <summary>Lists the journals of past <c>layout apply</c> runs, newest first.</summary>
public sealed class LayoutHistoryCommand(ILayoutJournal journal, CliRuntime runtime) : Command<GlobalSettings>
{
    /// <param name="RollbackLeft">Steps a rollback attempt could not undo yet (failed or blocked); 0 once rolled back or abandoned.</param>
    /// <param name="AbandonedAt">When 'layout rollback --abandon' gave up the steps that were left.</param>
    /// <param name="Source">null for 'layout apply', "watch" for a 'layout watch' session.</param>
    public sealed record Item(string Id, DateTimeOffset Time, string File, int Planned, int Changes, int Failed, bool RolledBack, DateTimeOffset? RolledBackAt, int RollbackLeft, DateTimeOffset? AbandonedAt, string? Source);

    public override int Execute(CommandContext context, GlobalSettings settings, CancellationToken cancellationToken)
    {
        var items = journal.List()
            .Select(r => new Item(r.Id, r.Time, r.File, r.Planned, r.Done, r.Failed, r.RolledBackAt is not null, r.RolledBackAt,
                r.Open ? r.RollbackFailed + r.RollbackBlocked : 0, r.AbandonedAt, r.Source))
            .ToList();

        runtime.Emit(items, console =>
        {
            if (items.Count == 0)
            {
                console.MarkupLine("[grey]No layout has been applied yet.[/]");
                return;
            }

            var table = new Table()
                .Border(TableBorder.Simple)
                .AddColumn(new TableColumn("Id").NoWrap())
                .AddColumn(new TableColumn("Time").NoWrap())
                .AddColumn("File")
                .AddColumn(new TableColumn("Changes").RightAligned())
                .AddColumn(new TableColumn("Failed").RightAligned())
                .AddColumn(new TableColumn("Rolled back").NoWrap());

            foreach (var item in items)
            {
                table.AddRow(
                    Markup.Escape(item.Id),
                    item.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                    Markup.Escape(Path.GetFileName(item.File)) + (item.Source == LayoutJournalRecord.WatchSource ? " [grey](watch)[/]" : string.Empty),
                    item.Changes == item.Planned ? item.Changes.ToString() : $"{item.Changes}/{item.Planned}",
                    item.Failed == 0 ? "[grey]0[/]" : $"[red]{item.Failed}[/]",
                    item.RolledBackAt is { } at ? $"yes, {at.ToLocalTime():yyyy-MM-dd HH:mm}"
                        : item.AbandonedAt is { } gaveUp ? $"[grey]abandoned, {gaveUp.ToLocalTime():yyyy-MM-dd HH:mm}[/]"
                        : item.RollbackLeft > 0 ? $"[yellow]partly ({item.RollbackLeft} left)[/]"
                        : "[grey]no[/]");
            }

            console.Write(table);
        });
        return ExitCodes.Success;
    }
}
