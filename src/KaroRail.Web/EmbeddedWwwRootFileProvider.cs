using System.Collections;
using System.Reflection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace KaroRail.Web;

/// <summary>
/// Serves bundled wwwroot static assets embedded inside the KaroRail.Web assembly when loose files are absent.
/// </summary>
internal sealed class EmbeddedWwwRootFileProvider : IFileProvider
{
    private const string Prefix = "wwwroot/";
    private readonly Assembly _assembly;
    private readonly Dictionary<string, string> _files;
    private readonly DateTimeOffset _lastModified;

    public EmbeddedWwwRootFileProvider(Assembly assembly)
    {
        _assembly = assembly;
        _lastModified = ResolveLastModified();
        _files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                _files[name[Prefix.Length..]] = name;
        }
    }

    public IFileInfo GetFileInfo(string subpath)
    {
        var key = NormalizePath(subpath);
        if (string.IsNullOrEmpty(key) || !_files.TryGetValue(key, out var resourceName))
            return new NotFoundFileInfo(subpath ?? string.Empty);

        return new EmbeddedAssetFileInfo(_assembly, resourceName, Path.GetFileName(key), _lastModified);
    }

    public IDirectoryContents GetDirectoryContents(string subpath)
    {
        var prefix = NormalizePath(subpath);
        var entries = new List<IFileInfo>();
        var seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, resourceName) in _files)
        {
            string rest;
            if (string.IsNullOrEmpty(prefix))
            {
                rest = key;
            }
            else if (key.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                rest = key[(prefix.Length + 1)..];
            }
            else
            {
                continue;
            }

            var slash = rest.IndexOf('/');
            if (slash < 0)
            {
                entries.Add(new EmbeddedAssetFileInfo(_assembly, resourceName, rest, _lastModified));
            }
            else if (seenDirs.Add(rest[..slash]))
            {
                entries.Add(new VirtualDirectoryInfo(rest[..slash], _lastModified));
            }
        }

        return entries.Count > 0
            ? new EnumerableDirectoryContents(entries)
            : NotFoundDirectoryContents.Singleton;
    }

    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

    private static string NormalizePath(string? subpath)
        => string.IsNullOrWhiteSpace(subpath)
            ? string.Empty
            : subpath.Replace('\\', '/').Trim('/');

    private static DateTimeOffset ResolveLastModified()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath) && File.Exists(processPath))
                return new DateTimeOffset(File.GetLastWriteTimeUtc(processPath), TimeSpan.Zero);
        }
        catch { }

        return new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class EmbeddedAssetFileInfo : IFileInfo
    {
        private readonly Assembly _assembly;
        private readonly string _resourceName;
        private long? _length;

        public EmbeddedAssetFileInfo(Assembly assembly, string resourceName, string name, DateTimeOffset lastModified)
        {
            _assembly = assembly;
            _resourceName = resourceName;
            Name = name;
            LastModified = lastModified;
        }

        public bool Exists => true;
        public bool IsDirectory => false;
        public string? PhysicalPath => null;
        public string Name { get; }
        public DateTimeOffset LastModified { get; }

        public long Length
        {
            get
            {
                if (_length.HasValue)
                    return _length.Value;

                using var stream = _assembly.GetManifestResourceStream(_resourceName);
                _length = stream?.Length ?? 0;
                return _length.Value;
            }
        }

        public Stream CreateReadStream()
            => _assembly.GetManifestResourceStream(_resourceName)
               ?? throw new FileNotFoundException($"Missing embedded asset: {_resourceName}");
    }

    private sealed class VirtualDirectoryInfo(string name, DateTimeOffset lastModified) : IFileInfo
    {
        public bool Exists => true;
        public bool IsDirectory => true;
        public long Length => -1;
        public string? PhysicalPath => null;
        public string Name => name;
        public DateTimeOffset LastModified => lastModified;
        public Stream CreateReadStream() => throw new NotSupportedException();
    }

    private sealed class EnumerableDirectoryContents(IReadOnlyList<IFileInfo> entries) : IDirectoryContents
    {
        public bool Exists => true;
        public IEnumerator<IFileInfo> GetEnumerator() => entries.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => entries.GetEnumerator();
    }
}
