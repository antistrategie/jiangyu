using System.Buffers.Binary;
using System.Text;
using Jiangyu.Loader.Templates;
using Xunit;

namespace Jiangyu.Loader.Tests;

public class PackagedAssetPathsTests
{
    // A serialised file as Unity 6000.0 writes globalgamemanagers: the header, the types, the
    // objects, then the objects' data, with the index as the second object.
    internal static byte[] File(params string[] paths)
    {
        var data = new List<byte>(new byte[24]);
        var start = data.Count;
        Int(data, paths.Length);
        foreach (var path in paths)
        {
            var text = Encoding.UTF8.GetBytes(path);
            Int(data, text.Length);
            data.AddRange(text);
            Pad(data, 0);
            data.AddRange(new byte[12]);
        }

        var head = new List<byte>(new byte[48]);
        head.AddRange(Encoding.ASCII.GetBytes("6000.0.82f1\0"));
        Int(head, 19);
        head.Add(0);
        Int(head, 3);
        // A script type carries a second hash, by its class or by its script index.
        foreach (var (type, script, hashes) in new[] { (114, 0, 2), (129, -1, 1), (147, -1, 1) })
        {
            Int(head, type);
            head.Add(0);
            head.AddRange(BitConverter.GetBytes((short)script));
            head.AddRange(new byte[16 * hashes]);
        }
        Int(head, 2);
        foreach (var (at, type) in new[] { (0, 1), (start, 2) })
        {
            Pad(head, 0);
            head.AddRange(BitConverter.GetBytes(7L));
            head.AddRange(BitConverter.GetBytes((long)at));
            Int(head, 24);
            Int(head, type);
        }
        Pad(head, 0);

        var file = head.Concat(data).ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), 22);
        BinaryPrimitives.WriteInt64BigEndian(file.AsSpan(32), head.Count);
        return file;
    }

    private static void Int(List<byte> bytes, int value) => bytes.AddRange(BitConverter.GetBytes(value));

    private static void Pad(List<byte> bytes, byte with)
    {
        while (bytes.Count % 4 != 0)
            bytes.Add(with);
    }

    [Fact]
    public void AFolderHasThePathsInsideItInFileOrder()
    {
        var paths = PackagedAssetPaths.Parse(File(
            "data/items", "data/items/armor/vest", "data/items/rifle", "data/items_old/rifle_old", "data/skills/shoot"));

        Assert.Equal(5, paths.Count);
        var expected = new[] { "data/items", "data/items/armor/vest", "data/items/rifle" };
        Assert.Equal(expected, paths.In("Data/Items/"));
        Assert.Equal(expected, paths.In("data/items"));
        Assert.Empty(paths.In("Data/Nothing/"));
    }

    // A skill lists its path once for itself and once for each of its event handlers.
    [Fact]
    public void AnAssetStoredWithPartsIsOnePath()
    {
        var paths = PackagedAssetPaths.Parse(File("data/skills/shoot", "data/skills/shoot", "data/skills/shoot", "data/skills/walk"));

        Assert.Equal(new[] { "data/skills/shoot", "data/skills/walk" }, paths.In("Data/Skills/"));
        Assert.False(paths.IsShared("shoot"));
    }

    [Fact]
    public void ANameAtTwoPathsIsShared()
    {
        var paths = PackagedAssetPaths.Parse(File("data/barks/bog/hit", "data/barks/pike/hit", "data/barks/pike/miss"));

        Assert.True(paths.IsShared("hit"));
        Assert.False(paths.IsShared("miss"));
        Assert.Equal("hit", PackagedAssetPaths.NameOf("data/barks/bog/hit"));
    }

    [Fact]
    public void AFileInAnotherFormIsRefused()
    {
        var newer = File("data/a");
        BinaryPrimitives.WriteUInt32BigEndian(newer.AsSpan(8), 23);
        var bigEndian = File("data/a");
        bigEndian[16] = 1;
        var typeTrees = File("data/a");
        typeTrees[64] = 1;

        Assert.Throws<InvalidDataException>(() => PackagedAssetPaths.Parse(newer));
        Assert.Throws<InvalidDataException>(() => PackagedAssetPaths.Parse(bigEndian));
        Assert.Throws<InvalidDataException>(() => PackagedAssetPaths.Parse(typeTrees));
        Assert.ThrowsAny<Exception>(() => PackagedAssetPaths.Parse(File("data/a", "data/b")[..^16]));
    }
}
