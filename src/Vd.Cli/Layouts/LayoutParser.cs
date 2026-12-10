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
            var map = Map(node, "a desktop entry", "name", "from", "windows", "tabs");
            var name = Scalar(Required(map, node, "name", "a desktop entry"), "name");
            var from = map.TryGetValue("from", out var fromNode) ? Scalar(fromNode, "from") : null;

            var windows = map.TryGetValue("windows", out var windowsNode)
                ? Sequence(windowsNode, "windows").Select(WindowRule).ToList()
                : [];
            var tabs = map.TryGetValue("tabs", out var tabsNode)
                ? Sequence(tabsNode, "tabs").Select(TabRule).ToList()
                : [];

            return new LayoutDesktop(name, from, windows, tabs, Line(node));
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
