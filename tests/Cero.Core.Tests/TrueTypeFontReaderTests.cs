using System.Buffers.Binary;
using System.Text;
using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class TrueTypeFontReaderTests : IDisposable
{
    private readonly string _tempDir;

    public TrueTypeFontReaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CeroFontTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Theory]
    [InlineData("font.ttf", true)]
    [InlineData("font.OTF", true)]
    [InlineData("collection.ttc", true)]
    [InlineData("font.woff2", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSupportedFontFile_ChecksExtension(string? path, bool expected)
    {
        Assert.Equal(expected, TrueTypeFontReader.IsSupportedFontFile(path));
    }

    [Fact]
    public void TryGetFamilyName_PrefersWindowsEnglishLegacyNameOverTypographic()
    {
        string path = Path.Combine(_tempDir, "legacy-pref.ttf");
        File.WriteAllBytes(path, BuildMinimalTtf(
            (3, 1, 0x0409, 16, "Roboto Condensed"),
            (3, 1, 0x0409, 1, "Roboto Condensed Medium")));

        Assert.Equal("Roboto Condensed Medium", TrueTypeFontReader.TryGetFamilyName(path));
    }

    [Fact]
    public void TryGetFamilyName_FallsBackToTypographicAndHandlesTtcCollection()
    {
        string typographicPath = Path.Combine(_tempDir, "typo.ttf");
        File.WriteAllBytes(typographicPath, BuildMinimalTtf(
            (3, 1, 0x0409, 16, "Custom Family")));
        Assert.Equal("Custom Family", TrueTypeFontReader.TryGetFamilyName(typographicPath));

        byte[] innerFont = BuildMinimalTtf(baseOffset: 16, (1, 0, 0, 1, "Mac Legacy Font"));
        byte[] ttc = new byte[16 + innerFont.Length];
        Encoding.ASCII.GetBytes("ttcf").CopyTo(ttc, 0);
        BinaryPrimitives.WriteUInt32BigEndian(ttc.AsSpan(8, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(ttc.AsSpan(12, 4), 16);
        innerFont.CopyTo(ttc, 16);

        string ttcPath = Path.Combine(_tempDir, "sample.ttc");
        File.WriteAllBytes(ttcPath, ttc);
        Assert.Equal("Mac Legacy Font", TrueTypeFontReader.TryGetFamilyName(ttcPath));
    }

    [Fact]
    public void TryGetFamilyName_ReturnsNullForMissingOrTruncatedFiles()
    {
        Assert.Null(TrueTypeFontReader.TryGetFamilyName(Path.Combine(_tempDir, "missing.ttf")));

        string corruptPath = Path.Combine(_tempDir, "corrupt.ttf");
        File.WriteAllBytes(corruptPath, [0x00, 0x01, 0x00, 0x00, 0xFF]);
        Assert.Null(TrueTypeFontReader.TryGetFamilyName(corruptPath));
    }

    private static byte[] BuildMinimalTtf(params (ushort Platform, ushort Encoding, ushort Lang, ushort NameId, string Value)[] entries) =>
        BuildMinimalTtf(baseOffset: 0, entries);

    private static byte[] BuildMinimalTtf(uint baseOffset, params (ushort Platform, ushort Encoding, ushort Lang, ushort NameId, string Value)[] entries)
    {
        var stringData = new MemoryStream();
        var records = new List<(ushort Platform, ushort Encoding, ushort Lang, ushort NameId, ushort Length, ushort Offset)>();

        foreach (var e in entries)
        {
            byte[] encoded = e.Platform == 1
                ? Encoding.Latin1.GetBytes(e.Value)
                : Encoding.BigEndianUnicode.GetBytes(e.Value);
            records.Add((e.Platform, e.Encoding, e.Lang, e.NameId, (ushort)encoded.Length, (ushort)stringData.Position));
            stringData.Write(encoded);
        }

        byte[] strBytes = stringData.ToArray();
        int nameStringOffset = 6 + (records.Count * 12);
        byte[] nameTable = new byte[nameStringOffset + strBytes.Length];
        BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(2, 2), (ushort)records.Count);
        BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(4, 2), (ushort)nameStringOffset);

        for (int i = 0; i < records.Count; i++)
        {
            var r = records[i];
            int pos = 6 + (i * 12);
            BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(pos, 2), r.Platform);
            BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(pos + 2, 2), r.Encoding);
            BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(pos + 4, 2), r.Lang);
            BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(pos + 6, 2), r.NameId);
            BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(pos + 8, 2), r.Length);
            BinaryPrimitives.WriteUInt16BigEndian(nameTable.AsSpan(pos + 10, 2), r.Offset);
        }

        strBytes.CopyTo(nameTable, nameStringOffset);

        const int headerSize = 12;
        const int tableRecordSize = 16;
        int nameOffset = headerSize + tableRecordSize;
        byte[] font = new byte[nameOffset + nameTable.Length];
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(0, 4), 0x00010000);
        BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(4, 2), 1);
        Encoding.ASCII.GetBytes("name").CopyTo(font, headerSize);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headerSize + 8, 4), baseOffset + (uint)nameOffset);
        BinaryPrimitives.WriteUInt32BigEndian(font.AsSpan(headerSize + 12, 4), (uint)nameTable.Length);
        nameTable.CopyTo(font, nameOffset);
        return font;
    }
}

