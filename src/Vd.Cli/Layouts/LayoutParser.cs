using System.Globalization;
using System.Text.RegularExpressions;
using Vd.Cli.Common;
using Vd.Cli.Tabs;
using Vd.Cli.Windows;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Vd.Cli.Layouts;

/// <summary>
/// Reads a layout file. YAML by default; a <c>.json</c> file is read the same way (JSON is valid YAML).
/// Every problem is a usage error (exit 2) that names the file, the line and the field.
/// </summary>
public static partial class LayoutParser
{
    public const int CurrentVersion = 1;

    private const string Hint = "Run 'vd layout save example.vd.yaml' to see a valid layout of this machine, or see https://github.com/JKamsker/VirtualDesktopCli/blob/main/docs/layouts.md";

    public static bool IsJson(string path) => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// How a <c>url:</c> launch entry recognizes its tab without <c>tab:</c>: the host and path, not the exact URL. Sites
    /// redirect (http to https, to www., a trailing slash, an added query), and a tab that no longer carries the URL
    /// as written would never be found, so every apply would open the page again. Without a path, the whole site:
    /// <c>domain:HOST</c>; otherwise <c>url:HOST/PATH</c> (www. and a trailing slash left out, a port kept).
    /// </summary>
    public static string DefaultPageMatch(Uri uri)
    {
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0)
            return $"domain:{host}";
        return $"url:{host}{(uri.IsDefaultPort ? string.Empty : $":{uri.Port}")}{path}";
    }

    public static LayoutFile Load(string path)
    {
        if (!File.Exists(path))
        {
            throw CliException.NotFound($"Layout file '{path}' does not exist.",
                "Check the path, or write one with 'vd layout save <FILE>'.");
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw CliException.Conflict($"Cannot read layout file '{path}': {ex.Message}");
        }

        return Parse(text, path, IsJson(path));
    }

    public static LayoutFile Parse(string text, string path, bool json = false)
    {
        // JSON allows tabs as whitespace, YAML does not; a raw tab can't appear inside a JSON string.
        if (json)
            text = text.Replace('\t', ' ');

        var stream = new YamlStream();
        try
        {
            stream.Load(new StringReader(text));
        }
        catch (YamlException ex)
        {
            throw Error(path, ex.Start.Line, Clean(ex.InnerException is YamlException inner ? inner.Message : ex.Message));
        }

        if (stream.Documents.Count == 0)
            throw CliException.Usage($"{path} is empty.", Hint);
        if (stream.Documents.Count > 1)
            throw Error(path, stream.Documents[1].RootNode.Start.Line, "the file holds several YAML documents; put one layout in each file.");

        return new Reader(path).Root(stream.Documents[0].RootNode);
    }

    private static CliException Error(string path, long line, string message, string? hint = null) =>
        CliException.Usage($"{path}, line {line}: {message}", hint ?? Hint);

    /// <summary>YamlDotNet prefixes messages with "(Line: 3, Col: 1, Idx: 20) - (…): "; the line is reported separately.</summary>
    private static string Clean(string message) => LocationPrefix().Replace(message, string.Empty).Trim();

    [GeneratedRegex(@"^\(Line: [^)]*\) - \(Line: [^)]*\):\s*")]
    private static partial Regex LocationPrefix();

    private sealed class Reader(string path)
    {
        public LayoutFile Root(YamlNode node)
        {
            var root = Map(node, "the layout", "version", "desktops", "terminal", "options");

            var version = CurrentVersion;
            if (root.TryGetValue("version", out var versionNode))
            {
                var text = Scalar(versionNode, "version");
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) || version != CurrentVersion)
                    throw Fail(versionNode, $"version {text} is not supported; this vd reads version {CurrentVersion}.");
            }

            var desktops = root.TryGetValue("desktops", out var desktopsNode)
                ? Sequence(desktopsNode, "desktops").Select(Desktop).ToList()
                : [];
            var terminal = root.TryGetValue("terminal", out var terminalNode)
                ? Sequence(terminalNode, "terminal").Select(TerminalTitle).ToList()
                : [];
            var options = root.TryGetValue("options", out var optionsNode) ? Options(optionsNode) : LayoutOptions.Default;

            if (desktops.Count == 0 && terminal.Count == 0)
                throw Fail(node, "the layout has no 'desktops:' and no 'terminal:' entries, so there is nothing to arrange.");

            return new LayoutFile(path, version, desktops, terminal, options);
        }

        private LayoutDesktop Desktop(YamlNode node)
        {
            var map = Map(node, "a desktop entry", "name", "from", "windows", "tabs", "launch");
            var name = Scalar(Required(map, node, "name", "a desktop entry"), "name");
            var from = map.TryGetValue("from", out var fromNode) ? Scalar(fromNode, "from") : null;

            var windows = map.TryGetValue("windows", out var windowsNode)
                ? Sequence(windowsNode, "windows").Select(WindowRule).ToList()
                : [];
            var tabs = map.TryGetValue("tabs", out var tabsNode)
                ? Sequence(tabsNode, "tabs").Select(TabRule).ToList()
                : [];
            var launch = map.TryGetValue("launch", out var launchNode)
                ? Sequence(launchNode, "launch").Select(Launch).ToList()
                : [];

            return new LayoutDesktop(name, from, windows, tabs, launch, Line(node));
        }

        /// <summary>
        /// <c>- run: PROGRAM</c> with <c>args:</c> and <c>window:</c>, or <c>- url: URL</c> with <c>browser:</c> and
        /// <c>tab:</c>; both take <c>timeout:</c> (seconds). A program entry must say how to recognize its window,
        /// or vd could not tell that it runs already and would start it on every apply.
        /// </summary>
        private LayoutLaunch Launch(YamlNode node)
        {
            var map = Map(node, "a launch entry", "run", "args", "window", "url", "browser", "tab", "timeout");
            var hasRun = map.TryGetValue("run", out var runNode);
            var hasUrl = map.TryGetValue("url", out var urlNode);
            if (hasRun == hasUrl)
            {
                throw Fail(node, hasRun
                    ? "a launch entry has both 'run:' and 'url:'; give each its own '- ' entry."
                    : "a launch entry needs 'run:' (a program to start) or 'url:' (a page to open).");
            }

            var timeout = map.TryGetValue("timeout", out var timeoutNode) ? Timeout(timeoutNode) : LayoutLaunch.DefaultTimeout;

            if (hasRun)
            {
                foreach (var key in new[] { "browser", "tab" })
                {
                    if (map.TryGetValue(key, out var misplaced))
                        throw Fail(misplaced, $"'{key}:' belongs to a page entry ('url:'), not to a program entry ('run:').");
                }

                var run = Scalar(runNode!, "run");
                var args = map.TryGetValue("args", out var argsNode) ? Arguments(argsNode) : [];
                var windowNode = map.TryGetValue("window", out var w)
                    ? w
                    : throw Fail(node, $"'run: {run}' needs 'window:', a selector like proc:NAME&title:TEXT: if a window matches it, '{run}' "
                        + "is running already and is not started again; otherwise vd starts it and moves the window that matches.");
                var window = Scalar(windowNode, "window");
                WindowQuery? query = null;
                Validate(windowNode, () => query = WindowSelector.Parse(window));
                if (query!.Kind is WindowQueryKind.Active or WindowQueryKind.Handle or WindowQueryKind.ProcessId)
                {
                    throw Fail(windowNode, $"'window: {window}' names a window that is different every time; use proc:NAME, title:TEXT "
                        + "or proc:NAME&title:TEXT, so vd can tell whether the program runs already.");
                }

                return new LayoutLaunch(run, args, null, null, window, timeout, Line(node));
            }

            foreach (var key in new[] { "args", "window" })
            {
                if (map.TryGetValue(key, out var misplaced))
                    throw Fail(misplaced, $"'{key}:' belongs to a program entry ('run:'), not to a page entry ('url:'). A page is recognized by 'tab:'.");
            }

            var url = Scalar(urlNode!, "url");
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                throw Fail(urlNode!, $"'url: {url}' is not a web address; it has to start with http:// or https://.");

            string? browser = null;
            if (map.TryGetValue("browser", out var browserNode))
            {
                var text = Scalar(browserNode, "browser").ToLowerInvariant();
                browser = text == "default" ? null
                    : TabApps.Find(text) is { Key: not TabApps.Terminal } app ? app.Key
                    : throw Fail(browserNode, $"'browser: {text}' is not a browser vd knows; use {BrowserSyntax}.");
            }

            var tab = DefaultPageMatch(uri);
            if (map.TryGetValue("tab", out var tabNode))
            {
                tab = Scalar(tabNode, "tab");
                var selector = tab;
                Validate(tabNode, () => TabSelector.Parse(selector));
            }

            return new LayoutLaunch(null, [], url, browser, tab, timeout, Line(node));
        }

        public const string BrowserSyntax = "default, edge, chrome, firefox, brave, opera or vivaldi";

        /// <summary>A list of arguments, each passed to the program as it is written (not trimmed, never split).</summary>
        private List<string> Arguments(YamlNode node)
        {
            if (node is YamlScalarNode scalar && !IsNull(scalar))
            {
                throw Fail(node, "'args' must be a list with one argument per item, like args: [\"--new-window\", \"C:\\\\src\\\\orion\"]; "
                    + "vd never splits a line into arguments.");
            }

            return Sequence(node, "args").Select(item => item is YamlScalarNode { Value: { } value } argument && !IsNull(argument)
                    ? value
                    : throw Fail(item, "each item of 'args' must be a single value."))
                .ToList();
        }

        private TimeSpan Timeout(YamlNode node)
        {
            var text = Scalar(node, "timeout");
            var number = text.EndsWith('s') ? text[..^1].TrimEnd() : text;
            if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) || seconds < 1 || seconds > 300)
                throw Fail(node, $"'timeout: {text}' must be a number of seconds from 1 to 300 (default {LayoutLaunch.DefaultTimeout.TotalSeconds:0}).");
            return TimeSpan.FromSeconds(seconds);
        }

        private LayoutRule WindowRule(YamlNode node)
        {
            var match = Scalar(node, "a window rule");
            Validate(node, () => WindowSelector.Parse(match));
            return new LayoutRule(match, Line(node));
        }

        private LayoutTabRule TabRule(YamlNode node)
        {
            if (node is YamlScalarNode)
            {
                var text = Scalar(node, "a tab rule");
                Validate(node, () => TabSelector.Parse(text));
                return new LayoutTabRule(text, false, Line(node));
            }

            var map = Map(node, "a tab rule", "match", "window");
            var matchNode = Required(map, node, "match", "a tab rule");
            var match = Scalar(matchNode, "match");
            Validate(matchNode, () => TabSelector.Parse(match));

            var own = false;
            if (map.TryGetValue("window", out var windowNode))
            {
                own = Scalar(windowNode, "window").ToLowerInvariant() switch
                {
                    "own" => true,
                    "any" => false,
                    var other => throw Fail(windowNode, $"'window: {other}' is not valid; use 'own' (a browser window of their own) or 'any'."),
                };
            }

            return new LayoutTabRule(match, own, Line(node));
        }

        private LayoutTerminalTitle TerminalTitle(YamlNode node)
        {
            var map = Map(node, "a terminal entry", "tab", "title");
            var tabNode = Required(map, node, "tab", "a terminal entry");
            var tab = Scalar(tabNode, "tab");
            Validate(tabNode, () => TabSelector.Parse(tab));
            var title = Scalar(Required(map, node, "title", "a terminal entry"), "title");
            return new LayoutTerminalTitle(tab, title, Line(node));
        }

        private LayoutOptions Options(YamlNode node)
        {
            var map = Map(node, "options", "others", "order");

            string? others = null;
            var othersLine = 0;
            if (map.TryGetValue("others", out var othersNode))
            {
                var text = Scalar(othersNode, "others");
                others = text.Equals("stay", StringComparison.OrdinalIgnoreCase) ? null : text;
                othersLine = Line(othersNode);
            }

            var order = map.TryGetValue("order", out var orderNode) && Bool(orderNode, "order");
            return new LayoutOptions(others, othersLine, order);
        }

        private void Validate(YamlNode node, Action parse)
        {
            try
            {
                parse();
            }
            catch (CliException ex)
            {
                throw Fail(node, ex.Message, ex.Hint);
            }
        }

        private Dictionary<string, YamlNode> Map(YamlNode node, string what, params string[] allowed)
        {
            if (node is not YamlMappingNode mapping)
                throw Fail(node, $"{what} must be a mapping with {Keys(allowed)}.");

            var result = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
            foreach (var (keyNode, value) in mapping.Children)
            {
                var key = keyNode is YamlScalarNode { Value: { } k } ? k : throw Fail(keyNode, $"keys in {what} must be plain names.");
                if (!allowed.Contains(key, StringComparer.Ordinal))
                    throw Fail(keyNode, $"unknown key '{key}' in {what}; expected {Keys(allowed)}.");
                result[key] = value;
            }

            return result;
        }

        private YamlNode Required(Dictionary<string, YamlNode> map, YamlNode owner, string key, string what) =>
            map.TryGetValue(key, out var value) ? value : throw Fail(owner, $"{what} needs '{key}:'.");

        private string Scalar(YamlNode node, string field)
        {
            if (node is not YamlScalarNode scalar)
                throw Fail(node, $"'{field}' must be a single value, not a {(node is YamlSequenceNode ? "list" : "mapping")}.");
            if (IsNull(scalar) || string.IsNullOrWhiteSpace(scalar.Value))
                throw Fail(node, $"'{field}' is empty.");
            return scalar.Value!.Trim();
        }

        private bool Bool(YamlNode node, string field) => Scalar(node, field).ToLowerInvariant() switch
        {
            "true" or "yes" => true,
            "false" or "no" => false,
            var other => throw Fail(node, $"'{field}' must be true or false, not '{other}'."),
        };

        private IEnumerable<YamlNode> Sequence(YamlNode node, string field) => node switch
        {
            YamlSequenceNode sequence => sequence.Children,
            YamlScalarNode scalar when IsNull(scalar) => [],
            _ => throw Fail(node, $"'{field}' must be a list (one '- item' per line)."),
        };

        private static bool IsNull(YamlScalarNode scalar) =>
            scalar.Style == ScalarStyle.Plain && scalar.Value is null or "" or "~" or "null" or "Null" or "NULL";

        private static string Keys(string[] allowed) => string.Join(", ", allowed.Select(k => $"'{k}'"));

        private static int Line(YamlNode node) => (int)node.Start.Line;

        private CliException Fail(YamlNode node, string message, string? hint = null) => Error(path, node.Start.Line, message, hint);
    }
}
