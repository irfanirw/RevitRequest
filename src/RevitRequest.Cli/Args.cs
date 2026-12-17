namespace RevitRequest.Cli;

/// <summary>Tiny argument parser: positional values plus --flag and --key value (repeatable, comma lists).</summary>
public sealed class Args
{
    readonly Dictionary<string, List<string>> _opts = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Positional { get; } = new();

    public Args(IEnumerable<string> args, params string[] booleanFlags)
    {
        var bools = new HashSet<string>(booleanFlags, StringComparer.OrdinalIgnoreCase);
        var list = args.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            var a = list[i];
            if (!a.StartsWith("--")) { Positional.Add(a); continue; }
            var key = a[2..];
            string value = null;
            var eq = key.IndexOf('=');
            if (eq > 0) { value = key[(eq + 1)..]; key = key[..eq]; }
            if (value == null && bools.Contains(key)) { _flags.Add(key); continue; }
            if (value == null)
            {
                if (i + 1 >= list.Count) throw new UsageException($"Option --{key} needs a value.");
                value = list[++i];
            }
            if (!_opts.TryGetValue(key, out var vals)) _opts[key] = vals = new List<string>();
            vals.Add(value);
        }
    }

    public bool Flag(string name) => _flags.Contains(name);
    public string Get(string name, string fallback = null) => _opts.TryGetValue(name, out var v) ? v[^1] : fallback;
    public List<string> All(string name) => _opts.TryGetValue(name, out var v) ? v : new List<string>();
    public List<string> List(string name) => All(name)
        .SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();
    public int? Int(string name) => Get(name) is { } s ? (int.TryParse(s, out var n) ? n : throw new UsageException($"--{name} must be a number.")) : null;
}

public sealed class UsageException(string message) : Exception(message);
