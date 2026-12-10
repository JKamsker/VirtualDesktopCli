using System.Text.Json.Serialization;
using Spectre.Console;
using Vd.Cli.Tabs;
using Vd.Cli.Windows;

namespace Vd.Cli.Layouts;

/// <summary>JSON shape of one numbered change.</summary>
/// <param name="Desktop">The desktop the change targets, by the layout's name.</param>
/// <param name="Mode">tab.move: whole-window, existing-window or new-window.</param>
/// <param name="From">Old name, title or position.</param>
/// <param name="To">New name, title or position.</param>
/// <param name="Status">apply only: done, failed, or pending (not reached).</param>
/// <param name="Command">app.launch only: exactly what is started.</param>
public sealed record ChangeView(
    int Number,
    string Kind,
    string Text,
    string? Desktop,
    string? Window,
    IReadOnlyList<string>? Tabs,
    string? Mode,
    string? From,
    string? To,
    int? Line,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Status = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Command = null);

public sealed record NoteView(string Kind, string Message, int? Line)
{
    public static NoteView From(LayoutNote note) => new(note.Kind, note.Message, note.Line);
}

/// <summary>A change that failed, and why (like <c>data.failed</c> of the other multi-step commands).</summary>
public sealed record FailedChangeView(ChangeView Change, string Reason);

/// <summary>Human and JSON rendering for layout plans, runs and journals.</summary>
public static class LayoutFormat
{
    public static IReadOnlyList<ChangeView> Views(LayoutPlan plan) =>
        plan.Changes.Select((change, i) => View(i + 1, change)).ToList();

    public static ChangeView View(int number, LayoutChange change, string? status = null) => change switch
    {
        CreateDesktopChange c => new(number, c.Kind, $"create desktop '{c.Desktop.Name}'", c.Desktop.Name, null, null, null, null, c.Desktop.Name, c.Desktop.Entry?.Line, status),
        RenameDesktopChange r => new(number, r.Kind, $"rename desktop {r.Desktop.Existing!.Number} '{r.Desktop.Existing.DisplayName}' → '{r.NewName}'",
            r.Desktop.Name, null, null, null, r.OldName, r.NewName, r.Desktop.Entry?.Line, status),
        MoveDesktopChange m => new(number, m.Kind, $"move desktop '{m.Desktop.Name}' from position {m.From} to {m.To}",
            m.Desktop.Name, null, null, null, m.From.ToString(), m.To.ToString(), m.Desktop.Entry?.Line, status),
        RenameTerminalChange t => new(number, t.Kind, $"rename tab {t.Tab.Id} '{WindowFormat.Truncate(t.Tab.Title, 40)}' → '{t.Title}'",
            null, t.Tab.Window?.HandleHex, [t.Tab.Id], null, t.Tab.Title, t.Title, t.Line, status),
        MoveTabsChange t => TabsView(number, t, status),
        MoveWindowChange w => new(number, w.Kind, $"move window {w.Window.HandleHex} {w.Window.ProcessName} '{WindowFormat.Truncate(w.Window.Title, 40)}' → {w.Desktop.Name}",
            w.Desktop.Name, w.Window.HandleHex, null, null, w.Window.DesktopName ?? w.Window.DesktopNumber?.ToString(), w.Desktop.Name, null, status),
        LaunchChange l => new(number, l.Kind, LaunchText(l), l.Desktop.Name, null, null, null, null, l.Desktop.Name, l.Launch.Line, status, l.Command.Display),
        _ =>throw new InvalidOperationException($"Unknown change {change.Kind}."),
    };

    private static ChangeView TabsView(int number, MoveTabsChange change, string? status)
    {
        var step = change.Step;
        var ids = step.Tabs.Select(t => t.Id).ToList();
        var count = step.Tabs.Count == 1 ? "1 tab" : $"{step.Tabs.Count} tabs";
        var app = TabApps.DisplayName(step.App);
        var (mode, text) = step.Kind switch
        {
            TabMoveKind.WholeWindow => ("whole-window", $"move window {step.Window!.HandleHex} {app} (whole window, {count}) → {change.Desktop.Name}"),
            TabMoveKind.ExistingWindow => ("existing-window", $"move tabs {IdList(ids)} ({count}) into {app} window {step.Window?.HandleHex ?? "there"} → {change.Desktop.Name}"),
            _ => ("new-window", $"move tabs {IdList(ids)} ({count}, {(change.OwnWindow ? "own" : "new")} window) → {change.Desktop.Name}"),
        };
        return new ChangeView(number, change.Kind, text, change.Desktop.Name, step.Window?.HandleHex, ids, mode, null, change.Desktop.Name, null, status);
    }

    /// <summary>The exact command, so whoever confirms an apply sees what it runs.</summary>
    private static string LaunchText(LaunchChange change)
    {
        var wait = $"waits up to {change.Launch.Timeout.TotalSeconds:0}s for {(change.Launch.IsUrl ? "the tab" : $"'{change.Launch.Match}'")}";
        return change.Command.ShellOpen
            ? $"open {change.Command.Display} in the default browser → {change.Desktop.Name} ({wait})"
            : $"launch {change.Command.Display} → {change.Desktop.Name} ({wait})";
    }

    private static string IdList(IReadOnlyList<string> ids) =>
        ids.Count <= 4 ? string.Join(",", ids) : string.Join(",", ids.Take(3)) + $",… (+{ids.Count - 3})";

    /// <param name="planId">Printed last, so it can be passed to 'layout apply --expect'.</param>
    public static void WritePlan(IAnsiConsole console, string file, IReadOnlyList<ChangeView> changes, IReadOnlyList<NoteView> notes, int inPlace, string? planId = null)
    {
        console.MarkupLine(changes.Count == 0
            ? $"[green]{Markup.Escape(Path.GetFileName(file))} already matches:[/] nothing to change ({inPlace} in place)"
            : $"[bold]Changes ({changes.Count})[/] for {Markup.Escape(Path.GetFileName(file))}" + (inPlace > 0 ? $" [grey]({inPlace} already in place)[/]" : string.Empty));
        WriteChanges(console, changes);
        WriteNotes(console, notes);
        if (planId is not null && changes.Count > 0)
            console.MarkupLine($"[grey]Plan id: {planId}[/]");
    }

    public static void WriteChanges(IAnsiConsole console, IReadOnlyList<ChangeView> changes)
    {
        foreach (var line in ChangeLines(changes))
            console.MarkupLine(line);
    }

    public static void WriteNotes(IAnsiConsole console, IReadOnlyList<NoteView> notes)
    {
        foreach (var line in NoteLines(notes))
            console.MarkupLine(line);
    }

    /// <summary>Numbered change lines (markup), with the outcome after an apply.</summary>
    public static IEnumerable<string> ChangeLines(IReadOnlyList<ChangeView> changes)
    {
        var width = changes.Count >= 10 ? 2 : 1;
        foreach (var change in changes)
        {
            var mark = change.Status switch
            {
                "failed" => " [red]failed[/]",
                "pending" => " [grey]not reached[/]",
                _ => string.Empty,
            };
            yield return $"  {change.Number.ToString().PadLeft(width)}. {Markup.Escape(change.Text)}{mark}";
        }
    }

    public static IEnumerable<string> NoteLines(IReadOnlyList<NoteView> notes)
    {
        if (notes.Count == 0)
            yield break;

        yield return "[grey]Notes[/]";
        foreach (var note in notes)
            yield return $"  [grey]-[/] {(note.Line is { } line ? $"[grey]line {line}:[/] " : string.Empty)}{Markup.Escape(note.Message)}";
    }

    /// <summary>A summary line followed by detail lines, as one markup block for <c>Done</c>/<c>DonePartially</c>.</summary>
    public static string Block(string summary, IEnumerable<string> lines) =>
        string.Join("\n", new[] { summary }.Concat(lines));
}
