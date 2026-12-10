using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Completion;
using Vd.Cli.Desktops;
using Vd.Cli.Doctor;
using Vd.Cli.Layouts;
using Vd.Cli.Setup;
using Vd.Cli.Shell;
using Vd.Cli.Tabs;
using Vd.Cli.Tabs.Bridge;
using Vd.Cli.Tabs.Setup;
using Vd.Cli.Tabs.Terminal;
using Vd.Cli.Windows;

namespace Vd.Cli;

public static class Program
{
    // The shell's COM objects live in explorer; an STA thread mirrors how the original tool calls them.
    [STAThread]
    public static int Main(string[] args)
    {
        // Started by a browser for the tabs extension: stdout carries native messages, nothing else.
        if (NativeHost.IsInvocation(args))
            return NativeHost.Run();

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var runtime = new CliRuntime(new SystemConsoleFactory());
        runtime.Preconfigure(args);

        var services = new ServiceCollection();
        AddServices(services, runtime, new SystemTerminal());
        services.AddSingleton<IVirtualDesktopShell, ComVirtualDesktopShell>();
        services.AddSingleton<ITabBridge, PipeTabBridge>();
        services.AddSingleton<ITerminalTabs, UiaTerminalTabs>();
        services.AddSingleton<ISetupEnvironment, SystemSetupEnvironment>();
        services.AddSingleton<IWindowHints>(_ => new FileWindowHints());
        services.AddSingleton<ILayoutJournal>(_ => new FileLayoutJournal());
        services.AddSingleton<IAppLauncher, SystemAppLauncher>();
        services.AddSingleton<IWatchAutostart, SystemWatchAutostart>();

        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(config =>
        {
            Configure(config, runtime);
            // Help is written by Spectre itself, not through the runtime's consoles.
            if (args.Contains("--no-color"))
                config.Settings.Console = new SystemConsoleFactory().Create(stderr: false, noColor: true);
        });
        return app.Run(HelpArgs(args));
    }

    private static readonly string[] HelpFlags = ["-h", "--help"];

    /// <summary>
    /// Asking for help shows help, whatever else is on the line. Spectre gets this wrong in two ways: on a branch with a
    /// default command, a flag after --help runs that command ('vd desktop --help --no-color' listed the desktops), and on
    /// a branch without one, a global flag is an unknown option ('vd layout --help --no-color' failed). So with a help
    /// flag (before any '--'), the global output flags are dropped and the help flag ends the line; everything after it
    /// is ignored, as help ignores it anyway.
    /// </summary>
    public static string[] HelpArgs(string[] args)
    {
        var end = Array.IndexOf(args, "--");
        var help = Array.FindIndex(args, 0, end < 0 ? args.Length : end, a => HelpFlags.Contains(a));
        if (help < 0)
            return args;

        var kept = new List<string>();
        for (var i = 0; i < help; i++)
        {
            switch (args[i])
            {
                case "--json" or "--no-color" or "-q" or "--quiet" or "--verbose":
                    continue;
                case "--output":
                    i++; // and its value
                    continue;
                default:
                    kept.Add(args[i]);
                    break;
            }
        }

        kept.Add(args[help]);
        return [.. kept];
    }

    public static void AddServices(IServiceCollection services, CliRuntime runtime, ITerminal terminal)
    {
        services.AddSingleton(runtime);
        services.AddSingleton(terminal);
        services.AddSingleton<ConfirmationGuard>();
        services.AddSingleton(runtime.Log);
        services.AddSingleton(new SystemBoot());
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton(new LayoutLock());
        services.AddSingleton(new LayoutWatchLock());
        services.AddSingleton<WindowPinning>();
        services.AddSingleton<TabCatalog>();
        services.AddSingleton<TabMover>();
        services.AddSingleton<BrowserSetup>();
        services.AddSingleton<LayoutPlanner>();
        services.AddSingleton<LayoutExecutor>();
        services.AddSingleton<LayoutUndo>();
        services.AddSingleton<LayoutWatcher>();
    }

    public static void Configure(IConfigurator config, CliRuntime runtime)
    {
        config.SetApplicationName("vd");
        config.UseAssemblyInformationalVersion();
        config.SetInterceptor(new RuntimeInterceptor(runtime));
        config.Settings.Registrar.Register<ICommandInterceptor, UnknownBuildGuard>();
        config.Settings.CancellationExitCode = ExitCodes.Cancelled;

        // A mistyped flag must fail, not be ignored: 'desktop switch 2 --dryrun' would really switch.
        config.Settings.StrictParsing = true;
        config.SetExceptionHandler((ex, resolver) =>
            new CliErrorReporter(runtime, resolver?.Resolve(typeof(DiagnosticLog)) as DiagnosticLog ?? new DiagnosticLog()).Report(ex));

        config.AddExample("desktop", "list");
        config.AddExample("window", "move", "active", "2", "--follow");
        config.AddExample("desktop", "create", "--name", "Work", "--switch");
        config.AddExample("desktop", "rename", "current", "Mail");
        config.AddExample("window", "list", "--json");

        config.AddBranch("desktop", desktop =>
        {
            desktop.SetDescription("List, create, name, switch, reorder and remove virtual desktops");
            desktop.SetDefaultCommand<DesktopListCommand>();

            desktop.AddCommand<DesktopListCommand>("list").WithAlias("ls").WithData("desktop list")
                .WithDescription("List desktops (the current one is marked with *)")
                .WithExample("desktop", "list")
                .WithExample("desktop", "list", "--json");

            desktop.AddCommand<DesktopSwitchCommand>("switch").WithAlias("go").WithData("desktop switch")
                .WithDescription("Switch to a desktop")
                .WithExample("desktop", "switch", "2")
                .WithExample("desktop", "switch", "next", "--no-animation")
                .WithExample("desktop", "switch", "Mail");

            desktop.AddCommand<DesktopCreateCommand>("create").WithAlias("new").WithData("desktop create")
                .WithDescription("Create a desktop at the end of the list")
                .WithExample("desktop", "create", "--name", "Work", "--dry-run")
                .WithExample("desktop", "create", "--name", "Work", "--switch");

            desktop.AddCommand<DesktopRenameCommand>("rename").WithAlias("name").WithData("desktop rename")
                .WithDescription("Name a desktop, or clear its name with --clear")
                .WithExample("desktop", "rename", "current", "Mail")
                .WithExample("desktop", "rename", "3", "--clear");

            desktop.AddCommand<DesktopShowCommand>("show").WithData("desktop show")
                .WithDescription("Show one desktop and the windows on it")
                .WithExample("desktop", "show", "current");

            desktop.AddCommand<DesktopMoveCommand>("move").WithData("desktop move")
                .WithDescription("Reorder a desktop to a new position")
                .WithExample("desktop", "move", "Mail", "first");

            desktop.AddCommand<DesktopWallpaperCommand>("wallpaper").WithData("desktop wallpaper")
                .WithDescription("Set a desktop's wallpaper image")
                .WithExample("desktop", "wallpaper", "2", @"C:\Pictures\forest.jpg");

            desktop.AddCommand<DesktopRemoveCommand>("remove").WithAlias("rm").WithData("desktop remove")
                .WithDescription("[red]Destructive:[/] remove a desktop; its windows move to a fallback desktop. Asks first")
                .WithExample("desktop", "remove", "3", "--dry-run")
                .WithExample("desktop", "remove", "3", "--fallback", "1", "--yes");
        }).WithAlias("d");

        config.AddBranch("window", window =>
        {
            window.SetDescription("List windows and move or pin them across desktops");
            window.SetDefaultCommand<WindowListCommand>();

            window.AddCommand<WindowListCommand>("list").WithAlias("ls").WithData("window list")
                .WithDescription("List windows shown in Alt+Tab, with their desktop")
                .WithExample("window", "list")
                .WithExample("window", "list", "--desktop", "current")
                .WithExample("window", "list", "proc:code", "--json");

            window.AddCommand<WindowMoveCommand>("move").WithAlias("mv").WithData("window move")
                .WithDescription("Move windows to another desktop")
                .WithExample("window", "move", "active", "2", "--follow")
                .WithExample("window", "move", "0x1A2B3C", "Work")
                .WithExample("window", "move", "proc:chrome", "next", "--all", "--dry-run");

            window.AddCommand<WindowShowCommand>("show").WithData("window show")
                .WithDescription("Show one window's desktop, process and pin state")
                .WithExample("window", "show", "active");

            window.AddCommand<WindowPinCommand>("pin").WithData("window pin")
                .WithDescription("Show a window (or with --app, all of its app's windows) on every desktop")
                .WithExample("window", "pin", "active")
                .WithExample("window", "pin", "proc:spotify", "--app");

            window.AddCommand<WindowUnpinCommand>("unpin").WithData("window unpin")
                .WithDescription("Stop showing a window or app on every desktop")
                .WithExample("window", "unpin", "active");
        }).WithAlias("w");

        config.AddBranch("tab", tab =>
        {
            tab.SetDescription("List browser and Windows Terminal tabs, and move them across desktops");
            tab.SetDefaultCommand<TabListCommand>();

            tab.AddCommand<TabListCommand>("list").WithAlias("ls").WithData("tab list")
                .WithDescription("List tabs with their desktop, or summarize them with --group-by")
                .WithExample("tab", "list")
                .WithExample("tab", "list", "--group-by", "domain")
                .WithExample("tab", "list", "domain:github.com", "--desktop", "current")
                .WithExample("tab", "list", "--app", "terminal", "--json");

            tab.AddCommand<TabMoveCommand>("move").WithAlias("mv").WithData("tab move")
                .WithDescription("Move tabs to another desktop (into a browser window there, or a new one)")
                .WithExample("tab", "move", "domain:atlassian.net", "Orion", "--all", "--dry-run")
                .WithExample("tab", "move", "active", "next", "--follow")
                .WithExample("tab", "move", "edge:1234", "3", "--new-window");

            tab.AddCommand<TabShowCommand>("show").WithData("tab show")
                .WithDescription("Show one tab's URL, window and desktop; --content shows what a Terminal tab is doing")
                .WithExample("tab", "show", "active")
                .WithExample("tab", "show", "terminal:0x1A2B:2", "--content");

            tab.AddCommand<TabRenameCommand>("rename").WithAlias("name").WithData("tab rename")
                .WithDescription("Rename a Windows Terminal tab, e.g. after what runs in it")
                .WithExample("tab", "rename", "terminal:0x1A2B:2", "sandbox dev server")
                .WithExample("tab", "rename", "terminal:0x1A2B:2", "--clear");

            tab.AddCommand<TabFocusCommand>("focus").WithAlias("go").WithData("tab focus")
                .WithDescription("Switch to the tab's desktop and bring the tab to the front")
                .WithExample("tab", "focus", "title:Inbox");

            tab.AddCommand<TabCloseCommand>("close").WithData("tab close")
                .WithDescription("[red]Destructive:[/] close browser tabs. Asks first")
                .WithExample("tab", "close", "domain:youtube.com", "--all", "--dry-run")
                .WithExample("tab", "close", "edge:1234", "--yes");
        }).WithAlias("t");

        config.AddBranch("layout", layout =>
        {
            layout.SetDescription("Arrange desktops, windows and tabs from a layout file, and roll the change back");

            layout.AddCommand<LayoutPlanCommand>("plan").WithData("layout plan")
                .WithDescription("Show the numbered changes a layout file would make. Changes nothing")
                .WithExample("layout", "plan", "work.vd.yaml")
                .WithExample("layout", "plan", "work.vd.yaml", "--json");

            layout.AddCommand<LayoutApplyCommand>("apply").WithData("layout apply")
                .WithDescription("Apply a layout file; every change is journaled first so it can be rolled back. Asks first")
                .WithExample("layout", "apply", "work.vd.yaml", "--dry-run")
                .WithExample("layout", "apply", "work.vd.yaml", "--yes")
                .WithExample("layout", "apply", "work.vd.yaml", "--expect", "3f9a1c07b2", "--yes", "--json");

            layout.AddCommand<LayoutRollbackCommand>("rollback").WithData("layout rollback")
                .WithDescription("Undo the latest (or a given) layout apply. Asks first")
                .WithExample("layout", "rollback", "--dry-run")
                .WithExample("layout", "rollback", "20261210-101500", "--yes")
                .WithExample("layout", "rollback", "20261210-101500", "--force", "--yes");

            layout.AddCommand<LayoutSaveCommand>("save").WithData("layout save")
                .WithDescription("Write the current desktops, windows and tabs as a layout file")
                .WithExample("layout", "save", "today.vd.yaml")
                .WithExample("layout", "save", "today.json", "--force");

            layout.AddCommand<LayoutHistoryCommand>("history").WithData("layout history")
                .WithDescription("List past layout applies and whether they were rolled back")
                .WithExample("layout", "history");

            layout.AddCommand<LayoutWatchCommand>("watch").WithData("layout watch")
                .WithDescription("Keep placing new windows by a layout's window rules until Ctrl+C; --install runs it at every sign-in")
                .WithExample("layout", "watch", "work.vd.yaml")
                .WithExample("layout", "watch", "work.vd.yaml", "--existing", "--dry-run")
                .WithExample("layout", "watch", "work.vd.yaml", "--interval", "5", "--create-desktops", "--json")
                .WithExample("layout", "watch", "work.vd.yaml", "--install")
                .WithExample("layout", "watch", "--status");
        }).WithAlias("l");

        config.AddCommand<SetupCommand>("setup").WithData("setup")
            .WithDescription("Connect browsers for the tab commands: register vd and walk through adding its extension")
            .WithExample("setup")
            .WithExample("setup", "edge", "--dry-run")
            .WithExample("setup", "firefox", "--remove");

        config.AddCommand<DoctorCommand>("doctor").WithData("doctor")
            .WithDescription("Check whether vd works with this Windows build")
            .WithExample("doctor");

        config.AddCommand<CompletionCommand>("completion").WithData("completion")
            .WithDescription("Print the tab-completion script for PowerShell; load it from your $PROFILE")
            .WithExample("completion", "powershell");

        config.AddCommand<CompleteCommand>("__complete").WithData("__complete").IsHidden()
            .WithDescription("Completion candidates for a command line (used by the completion script)");
    }
}
