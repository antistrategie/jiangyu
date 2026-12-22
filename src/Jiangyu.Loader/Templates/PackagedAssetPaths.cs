using System.Buffers.Binary;
using System.Text;

namespace Jiangyu.Loader.Templates;

// JIANGYU-CONTRACT: Unity's own index of everything Resources can load is the ResourceManager
// object in Menace_Data/globalgamemanagers: a list of lower-case paths without extensions, each
// with a reference to its asset, sorted by path. An asset stored with parts of its own (a skill
// and its event handlers) lists its path once for each, the asset itself first. Unity version
// 6000.0.82f1 writes the file in serialised format 22, little-endian, without type trees. A file
// in any other form is refused rather than guessed at. Verified against the shipped file, 16,623
// entries over 12,000 paths, 2026-12-22.
/// <summary>
/// The paths of the game's packaged assets, which Unity knows but has no call to list.
/// </summary>
internal sealed class PackagedAssetPaths
{
    private const uint SupportedFormat = 22;
    private const int HeaderSize = 48;
    private const int MonoBehaviourClass = 114;
    private const int ResourceManagerClass = 147;

    private readonly List<string> _paths;
    private readonly HashSet<string> _sharedNames = new(StringComparer.Ordinal);

    private PackagedAssetPaths(List<string> paths)
    {
        _paths = paths;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            var name = NameOf(path);
            if (!names.Add(name))
                _sharedNames.Add(name);
        }
    }

    public int Count => _paths.Count;

    /// <summary>The paths a <c>Resources.LoadAll</c> of <paramref name="folder"/> covers, in the
    /// order it returns their assets.</summary>
    public IEnumerable<string> In(string folder)
    {
        var self = folder.TrimEnd('/').ToLowerInvariant();
        var inside = self + "/";
        return _paths.Where(path => path.StartsWith(inside, StringComparison.Ordinal) || path == self);
    }

    /// <summary>The last part of a path, which is its asset's name in lower case.</summary>
    public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>Whether more than one path ends in <paramref name="name"/>.</summary>
    public bool IsShared(string name) => _sharedNames.Contains(name);

    /// <summary>Reads the index from the contents of <c>globalgamemanagers</c>.</summary>
    public static PackagedAssetPaths Parse(byte[] file)
    {
        var format = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(8));
        if (format != SupportedFormat || file[16] != 0)
            throw new InvalidDataException($"serialised format {format}, big-endian {file[16]}, is not supported");
        var reader = new Reader(file, HeaderSize);
        var data = BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(32));

        reader.SkipText();
        reader.Skip(sizeof(int));
        if (reader.Byte() != 0)
            throw new InvalidDataException("type trees are not supported");

        var classes = new int[reader.Count()];
        for (var i = 0; i < classes.Length; i++)
        {
            classes[i] = reader.Int32();
            reader.Skip(1);
            var script = reader.Int16();
            const int hash = 16;
            reader.Skip(classes[i] == MonoBehaviourClass || script >= 0 ? 2 * hash : hash);
        }

        for (var left = reader.Count(); left > 0; left--)
        {
            reader.Align();
            reader.Skip(sizeof(long));
            var start = reader.Int64();
            reader.Skip(sizeof(int));
            if (classes[reader.Int32()] == ResourceManagerClass)
                return new PackagedAssetPaths(ReadPaths(new Reader(file, checked((int)(data + start)))));
        }
        throw new InvalidDataException("no ResourceManager object");
    }

    private static List<string> ReadPaths(Reader reader)
    {
        var paths = new List<string>();
        for (var left = reader.Count(); left > 0; left--)
        {
            var path = reader.Text();
            reader.Skip(sizeof(int) + sizeof(long));
            if (paths.Count == 0 || paths[^1] != path)
                paths.Add(path);
        }
        return paths;
    }

    private struct Reader
    {
        private readonly byte[] _file;
        private int _at;

        public Reader(byte[] file, int at)
        {
            _file = file;
            _at = at;
        }

        public void Skip(int bytes) => _at += bytes;
        public void Align() => _at = (_at + 3) & ~3;
        public byte Byte() => _file[_at++];
        public short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(sizeof(short)));
        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)));
        public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Take(sizeof(long)));

        // A length or a count. One larger than the file means the layout is not what it should be.
        public int Count()
        {
            var count = Int32();
            if (count < 0 || count > _file.Length)
                throw new InvalidDataException($"impossible count {count} at {_at - sizeof(int)}");
            return count;
        }

        public string Text()
        {
            var text = Encoding.UTF8.GetString(Take(Count()));
            Align();
            return text;
        }

        public void SkipText()
        {
            while (Byte() != 0)
            {
            }
        }

        private ReadOnlySpan<byte> Take(int bytes)
        {
            var span = _file.AsSpan(_at, bytes);
            _at += bytes;
            return span;
        }
    }
}
