using System.Text.RegularExpressions;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli.Layouts;

/// <summary>
/// Resolves a layout against the machine's current state into an ordered list of changes. Read-only.
/// <list type="bullet">
/// <item>Only what a rule matches moves; an item matched by rules of two desktops is an error.</item>
/// <item>Tab rules win over window rules for the tabs they match: the window moves with its other tabs, and a
/// window whose every tab is matched by tab rules is placed by those alone.</item>
/// <item>Tabs are planned against the state after the window moves, so a tab never joins a window that is about to
/// leave its desktop, and tabs already sitting in a window that moves with them stay put.</item>
/// </list>
/// </summary>
public sealed partial class LayoutPlanner(IVirtualDesktopShell shell, TabCatalog catalog, ITerminalTabs terminal, IAppLauncher launcher)
{
    private const string ConflictHint = "Make the rules more specific (title:, url:, an id or a handle) so each item matches the rules of one desktop.";

    /// <param name="launch">False (--no-launch): programs and pages of 'launch:' entries are noted, not started.</param>
    public LayoutPlan Plan(LayoutFile file, bool launch = true)
    {
        var desktops = shell.GetDesktops();
        var current = desktops.FirstOrDefault(d => d.IsCurrent)
            ?? throw CliException.Conflict("The shell did not report a current desktop.");
        var snapshot = catalog.Load();
        var foreground = shell.GetForegroundWindow();

        var context = new Context(file, snapshot);
        var planned = ResolveDesktops(file, desktops);

        foreach (var desktop in planned.Where(d => d.Created))
            context.Changes.Add(new CreateDesktopChange(desktop));

        foreach (var desktop in planned.Where(d => d.Existing is { } e && NeedsRename(e, d.Name)))
            context.Changes.Add(new RenameDesktopChange(desktop, desktop.Existing!.Name, desktop.Name));

        if (file.Options.Order)
            PlanOrder(planned, desktops, context);

        RequireShellFeatures(file, context.Changes);

        PlanTerminalTitles(file, current, foreground, context);

        var others = file.Options.Others is { } othersName ? ResolveOthers(file, othersName, planned, desktops) : null;
        var windowClaims = ClaimWindows(planned, context);
        var tabClaims = ClaimTabs(planned, foreground, context);
        ThrowConflicts(file, context);

        // Tab rules win: a window whose every tab is placed by tab rules is not moved by its window rule.
        var tabsByWindow = snapshot.Tabs.Where(t => t.Window is not null).GroupBy(t => t.Window!.Handle).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var (handle, claim) in windowClaims.ToList())
        {
            if (tabsByWindow.TryGetValue(handle, out var tabs) && tabs.All(tabClaims.ContainsKey))
            {
                windowClaims.Remove(handle);
                context.Notes.Add(new LayoutNote("tab-rules",
                    $"Window {claim.Window.HandleHex} is placed by its tab rules: each of its tabs matches one, so '{claim.Rule.Match}' does not move it.",
                    claim.Rule.Line));
            }
        }

        var tabPlan = PlanTabs(planned, windowClaims, tabClaims, tabsByWindow, context);

        foreach (var (_, claim) in windowClaims)
        {
            if (claim.Window.DesktopId == claim.Desktop.PlanId)
                context.InPlace++;
            else
                context.Changes.Add(new MoveWindowChange(claim.Window, claim.Desktop, $"'{claim.Rule.Match}' (line {claim.Rule.Line})"));
        }

        PlanLaunches(file, planned, foreground, launch, context);

        if (others is not null)
            SweepOthers(others, file.Options, windowClaims, tabPlan, foreground, context);

        if (snapshot.Unconnected.Count > 0 && file.Desktops.Any(d => d.Tabs.Count > 0))
        {
            foreach (var app in snapshot.Unconnected)
            {
                context.Notes.Add(new LayoutNote("unconnected",
                    $"{TabApps.DisplayName(app)} is running without the vd extension, so its tabs cannot match tab rules. Run 'vd setup {app}'."));
            }
        }

        return new LayoutPlan(file, planned, Ordered(context.Changes), context.Notes, context.InPlace);
    }

    /// <summary>Older Windows builds cannot name or reorder desktops; such a layout fails as a whole, before any change.</summary>
    private void RequireShellFeatures(LayoutFile file, List<LayoutChange> changes)
    {
        if (changes.Any(c => c is CreateDesktopChange or RenameDesktopChange))
            shell.Capabilities.Require(ShellFeature.DesktopNames, $"Layout {file.Path} creates or renames desktops, and a layout names every desktop it creates.");
        if (changes.Any(c => c is MoveDesktopChange))
            shell.Capabilities.Require(ShellFeature.ReorderDesktops, $"Layout {file.Path} sets options.order: true; remove it to keep the current order.");
    }

    /// <summary>Desktops first, then Terminal titles (before their windows can leave), then tabs, then windows.</summary>
    private static List<LayoutChange> Ordered(List<LayoutChange> changes) => changes
        .Select((change, index) => (change, index))
        .OrderBy(c => c.change switch
        {
            CreateDesktopChange => 0,
            RenameDesktopChange => 1,
            MoveDesktopChange => 2,
            RenameTerminalChange => 3,
            MoveTabsChange m => 4 + (int)m.Step.Kind,
            LaunchChange => 11,
            _ => 10,
        })
        .ThenBy(c => c.index)
        .Select(c => c.change)
        .ToList();

    private static List<PlannedDesktop> ResolveDesktops(LayoutFile file, IReadOnlyList<DesktopInfo> desktops)
    {
        // Two desktops may share a name, but then 'from:' has to say which entry is which.
        foreach (var group in file.Desktops.GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1 && g.Any(d => d.From is null)))
        {
            throw Error(file, group.Skip(1).First().Line,
                $"desktop '{group.Key}' is listed twice (lines {string.Join(" and ", group.Select(d => d.Line))}).",
                "Give each desktop entry its own name and put all of its rules in one entry, or give each of them a 'from:'.");
        }

        var planned = new List<PlannedDesktop>();
        foreach (var entry in file.Desktops)
        {
            DesktopInfo? existing;
            if (entry.From is { } from)
            {
                try
                {
                    existing = DesktopSelector.Resolve(from, desktops);
                }
                catch (CliException ex)
                {
                    throw new CliException(ex.Kind, ex.ExitCode, $"{file.Path}, line {entry.Line}: 'from: {from}': {ex.Message}", ex.Hint);
                }
            }
            else
            {
                // Only a real name counts: "Desktop 3" of an unnamed desktop is its position, which changes on reorder.
                var named = desktops.Where(d => d.Name?.Equals(entry.Name, StringComparison.OrdinalIgnoreCase) == true).ToList();
                if (named.Count > 1)
                {
                    throw Error(file, entry.Line,
                        $"desktops {string.Join(" and ", named.Select(d => d.Number))} are both called '{entry.Name}'.",
                        $"Add 'from: <number>' to say which one this entry means, e.g. 'from: {named[0].Number}'.");
                }

                existing = named.FirstOrDefault();
            }

            planned.Add(new PlannedDesktop(entry.Name, entry, existing));
        }

        foreach (var group in planned.Where(p => p.Existing is not null).GroupBy(p => p.Existing!.Id).Where(g => g.Count() > 1))
        {
            var entries = group.ToList();
            throw Error(file, entries[1].Entry!.Line,
                $"'{entries[1].Name}' and '{entries[0].Name}' (line {entries[0].Entry!.Line}) both claim desktop {entries[0].Existing!.Number} '{entries[0].Existing!.DisplayName}'.",
                "Each existing desktop can back one entry: point 'from:' at another desktop, or drop it to create a new one.");
        }

        // Renaming onto a name another, unlisted desktop already has would leave two desktops of that name.
        var claimed = planned.Where(p => p.Existing is not null).Select(p => p.Existing!.Id).ToHashSet();
        foreach (var desktop in planned.Where(p => p.Entry!.From is not null))
        {
            var clash = desktops.FirstOrDefault(d => !claimed.Contains(d.Id) && d.Name?.Equals(desktop.Name, StringComparison.OrdinalIgnoreCase) == true);
            if (clash is not null)
            {
                throw Error(file, desktop.Entry!.Line,
                    $"'from: {desktop.Entry.From}' would rename desktop {desktop.Existing!.Number} to '{desktop.Name}', but desktop {clash.Number} is already called that.",
                    $"List desktop {clash.Number} under another name, or drop 'from:' to use desktop {clash.Number}.");
            }
        }

        return planned;
    }

    /// <summary>Listed desktops take positions 1..n in file order; the others follow in their current order.</summary>
    private static void PlanOrder(List<PlannedDesktop> planned, IReadOnlyList<DesktopInfo> desktops, Context context)
    {
        var order = desktops.Select(d => d.Id).Concat(planned.Where(p => p.Created).Select(p => p.PlanId)).ToList();
        var byId = planned.ToDictionary(p => p.PlanId);
        for (var i = 0; i < planned.Count; i++)
        {
            var id = planned[i].PlanId;
            var from = order.IndexOf(id);
            if (from == i)
                continue;
            order.RemoveAt(from);
            order.Insert(i, id);
            context.Changes.Add(new MoveDesktopChange(byId[id], from + 1, i + 1));
        }
    }

    private void PlanTerminalTitles(LayoutFile file, DesktopInfo current, nint foreground, Context context)
    {
        var titled = new Dictionary<TabInfo, LayoutTerminalTitle>();
        foreach (var entry in file.Terminal)
        {
            if (TabSelector.HiddenTerminalTab(entry.Tab, context.Snapshot) is { } hidden)
            {
                context.Notes.Add(HiddenNote(entry.Tab, hidden.Window, "its title is left alone", entry.Line));
                continue;
            }

            TabInfo tab;
            try
            {
                tab = TabSelector.ResolveTargets(entry.Tab, context.Snapshot, foreground, allowMany: false)[0];
            }
            catch (CliException ex) when (ex.Kind == "not_found")
            {
                context.Notes.Add(new LayoutNote("unmatched", $"'{entry.Tab}' matches no tab; its title is left alone.", entry.Line));
                continue;
            }
            catch (CliException ex)
            {
                throw Error(file, entry.Line, ex.Message, LayoutHint(ex.Hint));
            }

            if (!tab.IsTerminal)
            {
                throw Error(file, entry.Line, $"'{entry.Tab}' is {Article(TabApps.DisplayName(tab.App))} tab; only Windows Terminal tabs can be renamed.",
                    "Use a terminal:0x…:N id from 'vd tab list --app terminal'.");
            }

            // Two entries for one tab: the one applied last would win, so the file has to say which title it means.
            if (titled.TryGetValue(tab, out var earlier))
            {
                if (earlier.Title == entry.Title)
                    continue;
                throw Error(file, entry.Line,
                    $"'{entry.Tab}' and '{earlier.Tab}' (line {earlier.Line}) both name tab {tab.Id}, with different titles ('{entry.Title}' and '{earlier.Title}').",
                    "Keep one 'terminal:' entry per tab.");
            }

            titled[tab] = entry;

            if (tab.Title == entry.Title)
            {
                context.InPlace++;
                continue;
            }

            if (tab.Window is { IsOnAllDesktops: false, DesktopId: { } desktop } window && desktop != current.Id)
            {
                context.Notes.Add(new LayoutNote("terminal",
                    $"{tab.Id} is on desktop {window.DesktopNumber}; {TabInfo.PartialReason}, so it is not renamed. Switch there ('vd tab focus {tab.Id}') and plan again.",
                    entry.Line));
                continue;
            }

            if (tab.Window is null || terminal.GetTabs(tab.Window.Handle).Count == 0)
            {
                context.Notes.Add(new LayoutNote("terminal", $"{tab.Id}: {TerminalReach.HiddenTabRow().Message} It is not renamed.", entry.Line));
                continue;
            }

            context.Changes.Add(new RenameTerminalChange(tab, entry.Title, entry.Line));
        }
    }

    /// <summary>
    /// <c>launch:</c> entries whose window or tab is missing become changes that start them. One that is there
    /// already is placed by its own rule (see <see cref="LayoutDesktop.AllWindowRules"/>) and only noted here.
    /// </summary>
    private void PlanLaunches(LayoutFile file, List<PlannedDesktop> planned, nint foreground, bool launch, Context context)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file.Path)) ?? Environment.CurrentDirectory;
        foreach (var desktop in planned)
        {
            foreach (var entry in desktop.Entry!.Launch)
            {
                if ((entry.IsUrl ? PageSkip(entry, foreground, context) : ProgramSkip(entry)) is { } reason)
                {
                    context.Notes.Add(new LayoutNote("launch", $"'{entry.Label}' is not started: {reason}", entry.Line));
                    continue;
                }

                var command = entry.IsUrl ? PageCommand(entry, context) : ProgramCommand(entry, folder, context);
                if (command is null)
                    continue;

                if (LaunchCommand.UnsafeBatchArgument(command.Executable, command.Arguments) is { } unsafeArgument)
                {
                    throw CliException.Usage(
                        $"{file.Path}, line {entry.Line}: '{entry.Run}' is a batch file ({command.Executable}), which Windows runs through cmd.exe, "
                        + $"and cmd.exe would read part of the argument '{unsafeArgument}' as a command. vd does not start it.",
                        "Leave & | < > ^ % ! \" and line breaks out of 'args:' for a .cmd or .bat program, or point 'run:' at the program it starts (an .exe).");
                }

                if (!launch)
                {
                    context.Notes.Add(new LayoutNote("launch", $"Not started (--no-launch): {command.Display}", entry.Line));
                    continue;
                }

                context.Changes.Add(new LaunchChange(entry, desktop, command));
            }
        }
    }

    private string? ProgramSkip(LayoutLaunch entry)
    {
        IReadOnlyList<WindowInfo> running;
        try
        {
            running = WindowSelector.Resolve(entry.Match, shell);
        }
        catch (CliException ex) when (ex.Kind == "not_found")
        {
            return null;
        }

        return $"{Describe(running[0])}{(running.Count > 1 ? $" (and {running.Count - 1} more)" : string.Empty)} matches '{entry.Match}', so it runs already.";
    }

    private string? PageSkip(LayoutLaunch entry, nint foreground, Context context)
    {
        try
        {
            var open = TabSelector.Resolve(entry.Match, context.Snapshot, foreground);
            return $"tab {open[0].Id} '{WindowFormat.Truncate(open[0].Title, 40)}' matches '{entry.Match}', so it is open already.";
        }
        catch (CliException ex) when (ex.Kind == "not_found")
        {
        }

        // A browser without the extension hides its tabs: the page may well be open, and opening it on every apply
        // would pile up copies.
        var browser = entry.Browser ?? launcher.DefaultBrowser();
        var hidden = browser is null ? context.Snapshot.Unconnected.FirstOrDefault() : context.Snapshot.Unconnected.FirstOrDefault(b => b == browser);
        return hidden is null
            ? null
            : $"{TabApps.DisplayName(hidden)} is running without the vd extension, so vd cannot see whether the page is open already. Run 'vd setup {hidden}'.";
    }

    private LaunchCommand? ProgramCommand(LayoutLaunch entry, string folder, Context context)
    {
        if (launcher.FindProgram(entry.Run!, folder) is { } path)
            return new LaunchCommand(path, entry.Args);

        context.Notes.Add(new LayoutNote("launch",
            $"'{entry.Run}' is not started: it is no file, and neither on PATH nor in App Paths. Use its full path.", entry.Line));
        return null;
    }

    private LaunchCommand? PageCommand(LayoutLaunch entry, Context context)
    {
        // In a new window of a known browser, the page opens on this desktop, where vd finds it and moves it along.
        var browser = entry.Browser ?? launcher.DefaultBrowser();
        if (browser is not null && launcher.FindBrowser(browser) is { } executable)
            return new LaunchCommand(executable, [LaunchCommand.NewWindowFlag(browser), entry.Url!], browser);

        if (entry.Browser is not null)
        {
            context.Notes.Add(new LayoutNote("launch", $"'{entry.Url}' is not opened: {TabApps.DisplayName(entry.Browser)} is not installed.", entry.Line));
            return null;
        }

        return new LaunchCommand(entry.Url!, [], browser, ShellOpen: true);
    }

    private static PlannedDesktop ResolveOthers(LayoutFile file, string name, List<PlannedDesktop> planned, IReadOnlyList<DesktopInfo> desktops)
    {
        if (planned.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } listed)
            return listed;

        DesktopInfo desktop;
        try
        {
            desktop = DesktopSelector.Resolve(name, desktops);
        }
        catch (CliException ex)
        {
            throw new CliException(ex.Kind, ex.ExitCode, $"{file.Path}, line {file.Options.OthersLine}: 'others: {name}': {ex.Message}",
                "Name one of the layout's desktops, or 'stay' to leave unmatched windows where they are.");
        }

        return planned.FirstOrDefault(p => p.Existing?.Id == desktop.Id) ?? new PlannedDesktop(desktop.Name ?? desktop.DisplayName, null, desktop);
    }

    private Dictionary<nint, WindowClaim> ClaimWindows(List<PlannedDesktop> planned, Context context)
    {
        var claims = new Dictionary<nint, WindowClaim>();
        var pinned = new HashSet<nint>();
        foreach (var desktop in planned)
        {
            foreach (var rule in desktop.Entry!.AllWindowRules)
            {
                IReadOnlyList<WindowInfo> matches;
                try
                {
                    matches = WindowSelector.Resolve(rule.Match, shell);
                }
                catch (CliException ex) when (ex.Kind == "not_found")
                {
                    if (!rule.FromLaunch)
                        context.Notes.Add(new LayoutNote("unmatched", $"'{rule.Match}' matches no window.", rule.Line));
                    continue;
                }

                foreach (var window in matches)
                {
                    if (window.IsOnAllDesktops)
                    {
                        if (pinned.Add(window.Handle))
                            context.Notes.Add(new LayoutNote("pinned", $"{Describe(window)} is shown on all desktops; skipped.", rule.Line));
                        continue;
                    }

                    if (claims.TryGetValue(window.Handle, out var claim))
                    {
                        if (claim.Desktop != desktop)
                            context.Conflicts.Add($"{Describe(window)}: '{claim.Rule.Match}' (line {claim.Rule.Line}, {claim.Desktop.Name}) and '{rule.Match}' (line {rule.Line}, {desktop.Name})");
                        continue;
                    }

                    claims[window.Handle] = new WindowClaim(window, desktop, rule);
                }
            }
        }

        return claims;
    }

    private static Dictionary<TabInfo, TabClaim> ClaimTabs(List<PlannedDesktop> planned, nint foreground, Context context)
    {
        var claims = new Dictionary<TabInfo, TabClaim>();
        foreach (var desktop in planned)
        {
            foreach (var rule in desktop.Entry!.AllTabRules)
            {
                if (TabSelector.HiddenTerminalTab(rule.Match, context.Snapshot) is { } hidden)
                {
                    context.Notes.Add(HiddenNote(rule.Match, hidden.Window, "it stays where it is", rule.Line));

                    // The note promises it stays, so 'others' must not carry its window off either.
                    context.Held.Add(hidden.Window.Handle);
                    continue;
                }

                IReadOnlyList<TabInfo> matches;
                try
                {
                    matches = TabSelector.Resolve(rule.Match, context.Snapshot, foreground);
                }
                catch (CliException ex) when (ex.Kind == "not_found")
                {
                    if (!rule.FromLaunch)
                        context.Notes.Add(new LayoutNote("unmatched", $"'{rule.Match}' matches no tab.", rule.Line));
                    continue;
                }
                catch (CliException ex)
                {
                    throw Error(context.File, rule.Line, ex.Message, LayoutHint(ex.Hint));
                }

                foreach (var tab in matches)
                {
                    if (claims.TryGetValue(tab, out var claim))
                    {
                        if (claim.Desktop != desktop)
                            context.Conflicts.Add($"tab {tab.Id} '{WindowFormat.Truncate(tab.Title, 40)}': '{claim.Rule.Match}' (line {claim.Rule.Line}, {claim.Desktop.Name}) and '{rule.Match}' (line {rule.Line}, {desktop.Name})");
                        continue;
                    }

                    claims[tab] = new TabClaim(tab, desktop, rule);
                }
            }
        }

        return claims;
    }

    private static void ThrowConflicts(LayoutFile file, Context context)
    {
        if (context.Conflicts.Count == 0)
            return;

        var list = string.Concat(context.Conflicts.Select(c => "\n  " + c));
        throw CliException.Usage(
            $"{file.Path}: {(context.Conflicts.Count == 1 ? "1 item is" : $"{context.Conflicts.Count} items are")} matched by rules of two desktops:{list}",
            ConflictHint);
    }

    private static TabPlanResult PlanTabs(
        List<PlannedDesktop> planned,
        Dictionary<nint, WindowClaim> windowClaims,
        Dictionary<TabInfo, TabClaim> tabClaims,
        Dictionary<nint, List<TabInfo>> tabsByWindow,
        Context context)
    {
        var result = new TabPlanResult();
        if (tabClaims.Count == 0)
            return result;

        Guid? FutureDesktop(WindowInfo w) => windowClaims.TryGetValue(w.Handle, out var c) ? c.Desktop.PlanId : w.DesktopId;

        // Windows no tab may join: ones whose every tab leaves for other desktops (they empty out or move whole),
        // and ones a 'window: own' rule keeps for itself.
        var avoid = new HashSet<nint>();
        foreach (var (handle, tabs) in tabsByWindow)
        {
            if (tabs.All(tabClaims.ContainsKey) && tabs.All(t => tabClaims[t].Desktop.PlanId != FutureDesktop(t.Window!)))
            {
                avoid.Add(handle);
                result.Emptied.Add(handle);
            }
        }

        var ownGroups = tabClaims.Values.Where(c => c.Rule.OwnWindow).GroupBy(c => (c.Desktop, c.Rule)).ToList();
        var ownKept = new List<(PlannedDesktop Desktop, LayoutTabRule Rule, int Count)>();
        foreach (var group in ownGroups)
        {
            var tabs = group.Select(c => c.Tab).ToList();
            var window = tabs[0].Window;
            if (window is not null && tabs.All(t => t.Window?.Handle == window.Handle)
                && tabsByWindow[window.Handle].Count == tabs.Count && FutureDesktop(window) == group.Key.Desktop.PlanId)
            {
                avoid.Add(window.Handle);
                result.Kept.Add(window.Handle);
                ownKept.Add((group.Key.Desktop, group.Key.Rule, tabs.Count));
            }
        }

        var nowhere = Guid.NewGuid();
        var futureWindows = new Dictionary<nint, WindowInfo>();
        WindowInfo Future(WindowInfo w)
        {
            if (!futureWindows.TryGetValue(w.Handle, out var future))
            {
                var desktop = avoid.Contains(w.Handle) ? nowhere : FutureDesktop(w);
                futureWindows[w.Handle] = future = desktop == w.DesktopId ? w : w with { DesktopId = desktop };
            }

            return future;
        }

        var snapshot = context.Snapshot;
        var toFuture = snapshot.Tabs.ToDictionary(t => t, t => t.Window is null ? t : t with { Window = Future(t.Window) });
        var toOriginal = toFuture.ToDictionary(p => p.Value, p => p.Key);
        var future = new TabSnapshot(
            snapshot.Tabs.Select(t => toFuture[t]).ToList(),
            snapshot.Browsers.Select(s => s with { Windows = s.Windows.ToDictionary(w => w.Key, w => Future(w.Value)) }).ToList(),
            snapshot.Windows,
            snapshot.Unconnected);

        void Add(TabMovePlan plan, PlannedDesktop desktop, bool own)
        {
            foreach (var step in plan.Steps)
            {
                context.Changes.Add(new MoveTabsChange(step, desktop, own));
                if (step.Kind == TabMoveKind.WholeWindow)
                    result.MovedWhole.Add(step.Window!.Handle);
                else if (step.Kind == TabMoveKind.ExistingWindow && step.Window is not null)
                    result.JoinTargets.Add(step.Window.Handle);

                if (step.Tabs.Any(t => t.Partial))
                {
                    context.Notes.Add(new LayoutNote("partial",
                        $"Terminal window {step.Window?.HandleHex} moves whole, including tabs vd cannot see ({TabInfo.PartialReason})."));
                }
            }

            foreach (var tab in plan.AlreadyThere)
            {
                context.InPlace++;
                if (tab.Window is not null)
                    result.Hosts.Add(tab.Window.Handle);
            }

            foreach (var skip in plan.Skipped)
            {
                var original = toOriginal[skip.Tab];
                var claim = tabClaims[original];
                context.Notes.Add(new LayoutNote("skipped", $"Tab {skip.Tab.Id} '{WindowFormat.Truncate(skip.Tab.Title, 40)}' stays: {skip.Reason}", claim.Rule.Line));

                // A rule placed this tab; 'others' must not carry its window off to another desktop instead.
                if (original.Window is not null)
                    result.Hosts.Add(original.Window.Handle);
            }
        }

        foreach (var desktop in planned)
        {
            var any = tabClaims.Values.Where(c => c.Desktop == desktop && !c.Rule.OwnWindow).Select(c => toFuture[c.Tab]).ToList();
            if (any.Count > 0)
                Add(TabMovePlanner.Plan(any, future, desktop.Info, newWindow: false), desktop, own: false);

            foreach (var group in ownGroups.Where(g => g.Key.Desktop == desktop))
            {
                if (ownKept.Any(k => k.Desktop == desktop && k.Rule == group.Key.Rule))
                {
                    context.InPlace += group.Count();
                    continue;
                }

                Add(TabMovePlanner.Plan(group.Select(c => toFuture[c.Tab]).ToList(), future, desktop.Info, newWindow: true), desktop, own: true);
            }
        }

        return result;
    }

    /// <summary>
    /// <c>options.others</c>: windows no rule placed go to one desktop, except those holding tabs the plan keeps
    /// or adds to, and windows that empty out. The foreground window (normally the terminal running vd) stays.
    /// </summary>
    private void SweepOthers(PlannedDesktop others, LayoutOptions options, Dictionary<nint, WindowClaim> windowClaims, TabPlanResult tabs, nint foreground, Context context)
    {
        var placed = windowClaims.Keys
            .Concat(tabs.MovedWhole).Concat(tabs.JoinTargets).Concat(tabs.Hosts).Concat(tabs.Emptied).Concat(tabs.Kept)
            .Concat(context.Held)
            .ToHashSet();

        foreach (var window in shell.GetWindows())
        {
            if (window.IsOnAllDesktops || window.DesktopId is null || placed.Contains(window.Handle) || window.DesktopId == others.PlanId)
                continue;

            if (window.Handle == foreground)
            {
                context.Notes.Add(new LayoutNote("foreground",
                    $"{Describe(window)} is in the foreground (normally the terminal running vd), so 'others' leaves it where it is. List it under a desktop to move it.",
                    options.OthersLine));
                continue;
            }

            context.Changes.Add(new MoveWindowChange(window, others, $"'others: {options.Others}' (line {options.OthersLine})"));
        }
    }

    /// <summary>
    /// Names match case-insensitively, so 'main' keeps a desktop called 'Main'. An unnamed desktop claimed with
    /// 'from:' under a generated name ('Desktop 3', as 'layout save' writes it) stays unnamed, wherever it is now.
    /// </summary>
    private static bool NeedsRename(DesktopInfo existing, string name) => existing.Name is { } current
        ? !current.Equals(name, StringComparison.OrdinalIgnoreCase)
        : !GeneratedName().IsMatch(name);

    [GeneratedRegex(@"^Desktop \d+$", RegexOptions.IgnoreCase)]
    private static partial Regex GeneratedName();

    private static LayoutNote HiddenNote(string selector, WindowInfo window, string outcome, int line) => new("terminal",
        $"'{selector}' is on desktop {window.DesktopNumber} (hidden): {TabInfo.PartialReason}, so {outcome}. Switch there ('vd tab focus {selector}') and plan again.",
        line);

    /// <summary>A layout rule always means every match, so hints about --all do not apply inside a layout file.</summary>
    private static string? LayoutHint(string? hint) =>
        hint?.Contains("--all", StringComparison.Ordinal) == true
            ? "Use a more specific selector, like an id from 'vd tab list' or a handle from 'vd window list'."
            : hint;

    private static string Article(string word) => ("aeiouAEIOU".Contains(word[0]) ? "an " : "a ") + word;

    private static string Describe(WindowInfo w) => $"{w.HandleHex} {w.ProcessName} '{WindowFormat.Truncate(w.Title, 40)}'";

    private static CliException Error(LayoutFile file, int line, string message, string? hint) =>
        CliException.Usage($"{file.Path}, line {line}: {message}", hint);

    private sealed record WindowClaim(WindowInfo Window, PlannedDesktop Desktop, LayoutRule Rule);

    private sealed record TabClaim(TabInfo Tab, PlannedDesktop Desktop, LayoutTabRule Rule);

    private sealed class TabPlanResult
    {
        public HashSet<nint> MovedWhole { get; } = [];
        public HashSet<nint> JoinTargets { get; } = [];
        public HashSet<nint> Hosts { get; } = [];
        public HashSet<nint> Emptied { get; } = [];
        public HashSet<nint> Kept { get; } = [];
    }

    private sealed class Context(LayoutFile file, TabSnapshot snapshot)
    {
        public LayoutFile File { get; } = file;
        public TabSnapshot Snapshot { get; } = snapshot;
        public List<LayoutChange> Changes { get; } = [];
        public List<LayoutNote> Notes { get; } = [];
        public List<string> Conflicts { get; } = [];
        public int InPlace { get; set; }

        /// <summary>Windows a rule names but cannot place now (a hidden Terminal tab): 'others' leaves them alone.</summary>
        public HashSet<nint> Held { get; } = [];
    }
}
