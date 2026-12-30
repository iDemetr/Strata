using System.Buffers.Binary;
using System.Text;
using CORE.Indexing;
using Xunit;

namespace Strata.Core.Tests;

public sealed class ShortcutReaderTests
{
    private const string Link = @"Q:\Fiction\Links\Start.lnk";

    // All fixtures are byte arrays. No shortcut is opened or resolved on disk.
    private static byte[] Header(uint flags)
    {
        var bytes = new byte[76];
        Put(bytes, 0, 76);
        Guid.Parse("00021401-0000-0000-c000-000000000046").ToByteArray().CopyTo(bytes, 4);
        Put(bytes, 20, flags);
        return bytes;
    }

    private static void Put(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);

    internal static byte[] Local(string path, string suffix = "", string? widePath = null)
    {
        bool wide = widePath is not null;
        int header = wide ? 36 : 28;
        var local = Encoding.Latin1.GetBytes(path + "\0");
        var tail = Encoding.Latin1.GetBytes(suffix + "\0");
        var unicodeLocal = Encoding.Unicode.GetBytes((widePath ?? "") + "\0");
        var unicodeTail = Encoding.Unicode.GetBytes(suffix + "\0");
        int localOffset = header + 17;
        int tailOffset = localOffset + local.Length;
        int wideOffset = tailOffset + tail.Length;
        var info = new byte[wideOffset + (wide ? unicodeLocal.Length + unicodeTail.Length : 0)];
        Put(info, 0, (uint)info.Length);
        Put(info, 4, (uint)header);
        Put(info, 8, 1);
        Put(info, 12, (uint)header);
        Put(info, 16, (uint)localOffset);
        Put(info, 24, (uint)tailOffset);
        Put(info, header, 17);
        Put(info, header + 12, 16);
        local.CopyTo(info, localOffset);
        tail.CopyTo(info, tailOffset);
        if (wide)
        {
            Put(info, 28, (uint)wideOffset);
            Put(info, 32, (uint)(wideOffset + unicodeLocal.Length));
            unicodeLocal.CopyTo(info, wideOffset);
            unicodeTail.CopyTo(info, wideOffset + unicodeLocal.Length);
        }
        return [.. Header(2), .. info, 0, 0, 0, 0];
    }

    internal static byte[] Relative(string path, string? arguments = null)
    {
        var data = new List<byte>(Header(arguments is null ? 0x88u : 0xa8u));
        AddString(path);
        if (arguments is not null) AddString(arguments);
        data.AddRange([0, 0, 0, 0]);
        return data.ToArray();

        void AddString(string value)
        {
            data.Add((byte)value.Length);
            data.Add((byte)(value.Length >> 8));
            data.AddRange(Encoding.Unicode.GetBytes(value));
        }
    }

    [Fact]
    public void ReadsLocalAndRelativeExecutableTargets()
    {
        Assert.Equal(@"Q:\Fiction\App\Main.exe", ShortcutReader.LocalTarget(
            Local(@"q:\Fiction\App", "Main.exe"), Link));
        Assert.Equal(@"Q:\Fiction\App\Main.exe", ShortcutReader.LocalTarget(
            Relative(@"..\App\Main.exe", "--ignored"), Link));
        Assert.Equal(@"Q:\Fiction\猫.exe", ShortcutReader.LocalTarget(
            Local(@"Q:\Fiction\?.exe", widePath: @"Q:\Fiction\猫.exe"), Link));
        Assert.Equal(@"Q:\Fiction\猫.exe", ShortcutReader.LocalTarget(
            Local("Q:\\Fiction\\\u00e9.exe", widePath: @"Q:\Fiction\猫.exe"), Link));
    }

    [Fact]
    public void AcceptsKnownMetadataButRejectsConflictingRelativeTarget()
    {
        var local = Local(@"Q:\Fiction\Main.exe");
        Put(local, 20, 2 | 0x2000 | 0x80000);
        var tracker = new byte[0x60];
        Put(tracker, 0, 0x60);
        Put(tracker, 4, 0xa0000003);
        var properties = new byte[12];
        Put(properties, 0, 12);
        Put(properties, 4, 0xa0000009);
        byte[] withMetadata = [.. local[..^4], .. tracker, .. properties, 0, 0, 0, 0];
        Assert.Equal(@"Q:\Fiction\Main.exe", ShortcutReader.LocalTarget(withMetadata, Link));
        Put(withMetadata, local.Length - 4 + 4, 0xa0000001);
        Assert.Null(ShortcutReader.LocalTarget(withMetadata, Link));

        var relative = Relative(@"..\Other.exe");
        var conflicting = new byte[local.Length - 4 + relative.Length - 76];
        local.AsSpan(0, local.Length - 4).CopyTo(conflicting);
        relative.AsSpan(76).CopyTo(conflicting.AsSpan(local.Length - 4));
        Put(conflicting, 20, 2 | 0x88);
        Assert.Null(ShortcutReader.LocalTarget(conflicting, Link, out var conflict));
        Assert.Equal(new ShortcutConflict(@"Q:\Fiction\Main.exe", @"Q:\Fiction\Other.exe"), conflict);
    }

    [Theory]
    [InlineData(@"\\server\share\Main.exe")]
    [InlineData(@"\\?\Q:\Main.exe")]
    [InlineData(@"Q:\Fiction\NUL.exe")]
    [InlineData(@"Q:\Fiction\Main.cmd")]
    [InlineData(@"Q:\Fiction\..\Main.exe")]
    [InlineData(@"Q:\Fiction\Main.exe:stream")]
    public void RejectsUnsupportedLocalPaths(string path) =>
        Assert.Null(ShortcutReader.LocalTarget(Local(path), Link));

    [Theory]
    [InlineData(@"..\..\..\Main.exe")]
    [InlineData(@"\Main.exe")]
    [InlineData(@"Q:Main.exe")]
    [InlineData(@"..\App\Main.lnk")]
    public void RejectsUnsupportedRelativePaths(string path) =>
        Assert.Null(ShortcutReader.LocalTarget(Relative(path), Link));

    [Fact]
    public void RejectsMalformedOffsetsTruncationAndAlternativeTargets()
    {
        var valid = Local(@"Q:\Fiction\Main.exe");
        for (int length = 0; length < valid.Length; length++)
            Assert.Null(ShortcutReader.LocalTarget(valid.AsSpan(0, length), Link));
        var badOffset = (byte[])valid.Clone();
        Put(badOffset, 76 + 16, uint.MaxValue);
        Assert.Null(ShortcutReader.LocalTarget(badOffset, Link));
        var network = (byte[])valid.Clone();
        Put(network, 76 + 8, 3);
        Assert.Null(ShortcutReader.LocalTarget(network, Link));
        var extra = valid.Concat(new byte[] { 0, 0, 0, 0 }).ToArray();
        Assert.Null(ShortcutReader.LocalTarget(extra, Link));
        Assert.Null(ShortcutReader.LocalTarget(
            Local(@"Q:\Fiction\One.exe", widePath: @"Q:\Fiction\Two.exe"), Link));
    }
}
