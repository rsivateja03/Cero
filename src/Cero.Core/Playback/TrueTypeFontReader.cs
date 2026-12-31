using System.Buffers.Binary;
using System.Text;
using Cero.Core.Diagnostics;

namespace Cero.Core.Playback;

/// <summary>Reads the font family name from an OpenType/TrueType (.ttf, .otf, .ttc) file safely without native dependencies.</summary>
public static class TrueTypeFontReader
{
    private const uint TtcTag = 0x74746366; // 'ttcf'
    private const uint NameTag = 0x6E616D65; // 'name'
    private const int MaxFileBytes = 64 * 1024 * 1024;

    public static bool IsSupportedFontFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        string ext = Path.GetExtension(path);
        return ext.Equals(".ttf", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".otf", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".ttc", StringComparison.OrdinalIgnoreCase);
    }

    public static string? TryGetFamilyName(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 12 || info.Length > MaxFileBytes)
                return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var reader = new BinaryReader(stream);

            uint fontOffset = 0;
            uint firstTag = ReadUInt32BE(stream);
            if (firstTag == TtcTag)
            {
                if (stream.Length < 16)
                    return null;

                stream.Position = 8;
                uint numFonts = ReadUInt32BE(stream);
                if (numFonts == 0)
                    return null;

                fontOffset = ReadUInt32BE(stream);
                if ((ulong)fontOffset + 12UL > (ulong)stream.Length)
                    return null;
            }

            stream.Position = fontOffset + 4;
            ushort numTables = ReadUInt16BE(stream);
            long tableDirStart = fontOffset + 12;
            if (tableDirStart + (numTables * 16L) > stream.Length)
                return null;

            uint nameOffset = 0;
            uint nameLength = 0;
            for (int i = 0; i < numTables; i++)
            {
                stream.Position = tableDirStart + (i * 16L);
                uint tag = ReadUInt32BE(stream);
                _ = ReadUInt32BE(stream); // checksum
                uint offset = ReadUInt32BE(stream);
                uint length = ReadUInt32BE(stream);

                if (tag == NameTag)
                {
                    nameOffset = offset;
                    nameLength = length;
                    break;
                }
            }

            if (nameOffset == 0 || nameLength < 6 || nameOffset + (long)nameLength > stream.Length)
                return null;

            stream.Position = nameOffset;
            byte[] table = reader.ReadBytes((int)nameLength);
            if (table.Length < 6)
                return null;

            ushort count = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(2, 2));
            ushort stringOffset = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(4, 2));
            if (6 + (count * 12) > table.Length || stringOffset > table.Length)
                return null;

            string? preferredLegacyFamily = null;
            string? fallbackFamily = null;
            string? fallbackTypographic = null;

            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> rec = table.AsSpan(6 + (i * 12), 12);
                ushort platformId = BinaryPrimitives.ReadUInt16BigEndian(rec[..2]);
                ushort encodingId = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(2, 2));
                ushort languageId = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(4, 2));
                ushort nameId = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(6, 2));
                ushort len = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(8, 2));
                ushort off = BinaryPrimitives.ReadUInt16BigEndian(rec.Slice(10, 2));

                if (nameId is not (1 or 16))
                    continue;

                int start = stringOffset + off;
                if (len == 0 || start + len > table.Length)
                    continue;

                ReadOnlySpan<byte> strBytes = table.AsSpan(start, len);
                string? decoded = platformId switch
                {
                    3 when encodingId is 1 or 10 => Encoding.BigEndianUnicode.GetString(strBytes),
                    0 => Encoding.BigEndianUnicode.GetString(strBytes),
                    1 when encodingId == 0 => Encoding.Latin1.GetString(strBytes),
                    _ => null
                };

                if (string.IsNullOrWhiteSpace(decoded))
                    continue;

                decoded = decoded.Trim();
                bool isEnglishWindows = platformId == 3 && languageId == 0x0409;
                if (nameId == 1)
                {
                    // Prefer legacy family name (ID 1) because Windows/libass DirectWrite matches
                    // single-weight files like "Roboto Condensed Medium" by ID 1 rather than ID 16.
                    if (isEnglishWindows)
                    {
                        preferredLegacyFamily = decoded;
                        break;
                    }

                    fallbackFamily ??= decoded;
                }
                else if (nameId == 16)
                {
                    if (isEnglishWindows)
                        fallbackTypographic = decoded;
                    else
                        fallbackTypographic ??= decoded;
                }
            }

            return preferredLegacyFamily ?? fallbackFamily ?? fallbackTypographic;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            AppLog.Warn(LogLayer.Core, nameof(TrueTypeFontReader), $"Could not read font family name from '{path}'", ex);
            return null;
        }
    }

    private static ushort ReadUInt16BE(Stream stream)
    {
        Span<byte> buf = stackalloc byte[2];
        stream.ReadExactly(buf);
        return BinaryPrimitives.ReadUInt16BigEndian(buf);
    }

    private static uint ReadUInt32BE(Stream stream)
    {
        Span<byte> buf = stackalloc byte[4];
        stream.ReadExactly(buf);
        return BinaryPrimitives.ReadUInt32BigEndian(buf);
    }
}
