using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;
using Vd.Cli.Common;
using Vd.Cli.Desktops;
using Vd.Cli.Doctor;
using Vd.Cli.Shell;
using Vd.Cli.Windows;

namespace Vd.Cli;

public static class Program
{
    // The shell's COM objects live in explorer; an STA thread mirrors how the original tool calls them.
    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var runtime = new CliRuntime(new SystemConsoleFactory());
        runtime.Preconfigure(args);

        var services = new ServiceCollection();
        AddServices(services, runtime, new SystemTerminal());
        services.AddSingleton<IVirtualDesktopShell, ComVirtualDesktopShell>();

        var app = new CommandApp(new TypeRegistrar(services));
        app.Configure(config => Configure(config, runtime));
        return app.Run(args);
    }

    public static void AddServices(IServiceCollection services, CliRuntime runtime, ITerminal terminal)
    {
        services.AddSingleton(runtime);
        services.AddSingleton(terminal);
        services.AddSingleton<ConfirmationGuard>();
        services.AddSingleton(new DiagnosticLog());
        services.AddSingleton<WindowPinning>();
    }

    public static void Configure(IConfigurator config, CliRuntime runtime)
    {
        config.SetApplicationName("vd");
        config.UseAssemblyInformationalVersion();
        config.SetInterceptor(new RuntimeInterceptor(runtime));
        config.Settings.CancellationExitCode = ExitCodes.Cancelled;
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

        config.AddCommand<DoctorCommand>("doctor").WithData("doctor")
            .WithDescription("Check whether vd works with this Windows build")
            .WithExample("doctor");
    }
}
