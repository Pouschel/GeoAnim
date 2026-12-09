using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jint;
using Jint.Native;

namespace GeoAnim.Formulas;

/// <summary>
/// A formula as SVG: the content of an svg element (paths, filled with currentColor) and its viewBox in thousandths of
/// an em, with y downwards and the baseline at y = 0 (so <see cref="Y"/> is negative: the height above the baseline).
/// </summary>
public sealed record Formula(double X, double Y, double Width, double Height, string Svg);

/// <summary>
/// Turns AsciiMath into SVG with MathJax, which runs in the JavaScript engine Jint. The engine starts with the first
/// formula (under a second) and is kept; results are cached, in memory and on disk (<see cref="CacheFolder"/>: setting a
/// formula takes MathJax in Jint some 15 ms, a book has thousands; read again from disk it takes almost nothing).
/// Thread-safe.
/// </summary>
public static partial class MathRenderer
{
    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, Formula> Cache = new(StringComparer.Ordinal);
    private static readonly Assembly Assembly = typeof(MathRenderer).Assembly;
    private static readonly List<JsValue> Timers = new();
    private static Engine? engine;

    /// <summary>
    /// The folder of the formulas set before, also by earlier runs (one file each, named by a SHA-256 of the formula and
    /// of the version of MathJax and its settings – a size is not part of it: SVG scales); null: none. Default: the
    /// environment variable GEOANIM_FORMULA_CACHE ("off": none), else "geoanim-formulas" in the system's temporary folder.
    /// </summary>
    public static string? CacheFolder { get; set; } = Environment.GetEnvironmentVariable("GEOANIM_FORMULA_CACHE") switch
    {
        "off" => null,
        { Length: > 0 } folder => folder,
        _ => Path.Combine(Path.GetTempPath(), "geoanim-formulas"),
    };

    // what makes a formula's SVG: the files of MathJax (their names and sizes), the settings in Start, the cleaning up
    // after it (DataAttribute) – change Settings when changing those
    private const string Settings = "asciimath displaystyle false; mathjax-stix2; fontCache none; no data attributes; 1";

    private static string? version;

    /// <summary>The formula as SVG; throws <see cref="FormatException"/> if MathJax cannot render it.</summary>
    public static Formula Render(string asciiMath)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(asciiMath, out Formula? cached))
            {
                return cached;
            }
            string? file = CacheFile(asciiMath);
            if (file != null && ReadCached(file) is { } stored)
            {
                Cache[asciiMath] = stored;
                return stored;
            }
            Engine js = engine ??= Start();
            js.SetValue("formula", asciiMath);
            Await(js, """
                MathJax.asciimath2svgPromise(formula).then(function (node) {
                  var adaptor = MathJax.startup.adaptor;
                  var svg = adaptor.firstChild(node);
                  var errors = adaptor.tags(svg, 'g').filter(function (g) { return adaptor.getAttribute(g, 'data-mml-node') === 'merror'; });
                  return { box: adaptor.getAttribute(svg, 'viewBox'), svg: adaptor.innerHTML(svg), error: errors.length > 0 };
                })
                """);
            JsValue result = js.Evaluate("__result.value");
            if (result.Get("error").AsBoolean())
            {
                throw new FormatException($"The formula \"{asciiMath}\" cannot be rendered.");
            }
            double[] box = result.Get("box").AsString()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(v => double.Parse(v, CultureInfo.InvariantCulture))
                .ToArray();
            // the data-* attributes only serve MathJax's own menus and accessibility
            string svgContent = DataAttribute().Replace(result.Get("svg").AsString(), string.Empty);
            var formula = new Formula(box[0], box[1], box[2], box[3], svgContent);
            Cache[asciiMath] = formula;
            if (file != null)
            {
                WriteCached(file, formula);
            }
            return formula;
        }
    }

    // the file of a formula in the cache (folder/ab/abcdef….svgf), null without a cache
    private static string? CacheFile(string asciiMath)
    {
        if (CacheFolder == null)
        {
            return null;
        }
        version ??= Version();
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(version + "\n" + asciiMath)));
        return Path.Combine(CacheFolder, hash[..2], hash + ".svgf");
    }

    // the version of MathJax with its settings: its files' names and sizes, and Settings
    private static string Version()
    {
        var text = new StringBuilder(Settings);
        foreach (string name in Assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            using Stream? stream = Assembly.GetManifestResourceStream(name);
            text.Append('\n').Append(name).Append(' ').Append(stream?.Length ?? 0);
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    // "x y width height" in the first line, then the SVG; null if it is not there or cannot be read
    private static Formula? ReadCached(string file)
    {
        try
        {
            string text = File.ReadAllText(file, Encoding.UTF8);
            int end = text.IndexOf('\n');
            double[] box = end < 0 ? [] : text[..end].Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            return box.Length == 4 ? new Formula(box[0], box[1], box[2], box[3], text[(end + 1)..]) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    // written to a file of its own first, then moved: another run reading at the same time sees all or nothing
    private static void WriteCached(string file, Formula formula)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temporary = file + "." + Environment.ProcessId + ".tmp";
            string box = string.Join(' ', new[] { formula.X, formula.Y, formula.Width, formula.Height }.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
            File.WriteAllText(temporary, box + "\n" + formula.Svg, new UTF8Encoding(false));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (no cache then: the formula is set again next time)
        }
    }

    [GeneratedRegex("\\s(data-[a-z-]+|xmlns(:xlink)?)=\"[^\"]*\"")]
    private static partial Regex DataAttribute();

    private static Engine Start()
    {
        var js = new Engine(options => options.Strict(false));
        // MathJax loads its components and the font data on demand through this function
        js.SetValue("hostRequire", new Func<string, JsValue>(path =>
        {
            js.Execute(ReadResource(path));
            return JsValue.Undefined;
        }));
        js.SetValue("setTimeout", new Func<JsValue, JsValue, int>((callback, _) =>
        {
            Timers.Add(callback);
            return Timers.Count;
        }));
        js.SetValue("clearTimeout", new Action<JsValue>(_ => { }));
        js.Execute("""
            var global = this, globalThis = this;
            var console = { log: function () {}, warn: function () {}, error: function () {} };
            var MathJax = {
              loader: {
                load: ['input/asciimath', 'output/svg', 'adaptors/liteDOM'],
                paths: { mathjax: 'mathjax', fonts: 'fonts' },
                require: hostRequire
              },
              asciimath: { displaystyle: false },
              output: { font: 'mathjax-stix2' },
              svg: { fontCache: 'none' },
              startup: { typeset: false }
            };
            """);
        js.Execute(ReadResource("mathjax/startup.js"));
        Await(js, "MathJax.startup.promise");
        return js;
    }

    // "mathjax/input/asciimath.js" or "fonts/mathjax-stix2-font/svg/dynamic/greek.js" (".js" may be missing)
    private static string ReadResource(string path)
    {
        string name = path.StartsWith("fonts/", StringComparison.Ordinal) ? path.Substring("fonts/".Length) : path;
        if (!name.EndsWith(".js", StringComparison.Ordinal))
        {
            name += ".js";
        }
        string? resource = Assembly.GetManifestResourceNames().FirstOrDefault(n => n.Replace('\\', '/') == name)
            ?? throw new FormatException("MathJax file not found: " + path);
        using var reader = new StreamReader(Assembly.GetManifestResourceStream(resource)!);
        return reader.ReadToEnd();
    }

    // waits for a promise, running the timers MathJax sets meanwhile; the result is in __result
    private static void Await(Engine js, string promise)
    {
        js.Execute("var __result = { done: false }; Promise.resolve(" + promise + ").then("
            + "function (v) { __result.done = true; __result.value = v; },"
            + "function (e) { __result.done = true; __result.error = String(e && e.message || e); });");
        for (int round = 0; round < 10_000; round++)
        {
            js.Advanced.ProcessTasks();
            if (js.Evaluate("__result.done").AsBoolean())
            {
                JsValue error = js.Evaluate("__result.error");
                if (!error.IsUndefined())
                {
                    throw new FormatException("MathJax: " + error.AsString());
                }
                return;
            }
            List<JsValue> due = Timers.ToList();
            Timers.Clear();
            foreach (JsValue callback in due)
            {
                js.Invoke(callback);
            }
        }
        throw new FormatException("MathJax did not finish.");
    }
}
