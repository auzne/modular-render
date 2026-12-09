using System;
using System.Collections.Generic;
using System.Text;

namespace ModularRender.Core.Rigging;

/// <summary>
/// Lightweight, zero-dependency Shift-JIS (CP932) decoder for legacy MMD <c>.pmd</c> 1.0 files.
/// Uses the host runtime's CP932 encoding when registered, otherwise decodes ASCII, half-width Katakana,
/// full-width Hiragana/Katakana/digits/Latin, punctuation, and standard MMD Kanji natively.
/// </summary>
public static class ShiftJisDecoder
{
    private static readonly Encoding? RuntimeCp932 = TryGetRuntimeCp932();
    private static readonly Dictionary<ushort, char> KanjiTable = BuildKanjiTable();

    private static Dictionary<ushort, char> BuildKanjiTable() => new()
    {
        // Punctuation & symbols
        [0x8140] = '　',
        [0x8141] = '、',
        [0x8142] = '。',
        [0x8145] = '・',
        [0x8158] = '々',
        [0x815B] = 'ー',
        [0x8169] = '（',
        [0x816A] = '）',
        [0x8175] = '「',
        [0x8176] = '」',
        [0x8179] = '【',
        [0x817A] = '】',
        [0x817C] = '－',
        [0x8199] = '☆',
        [0x819A] = '★',

        // Core MMD Humanoid Bones, Morphs & Physics Kanji (verified CP932 codes)
        [0x9153] = '全',
        [0x9065] = '親',
        [0x89BA] = '下',
        [0x94BC] = '半',
        [0x9067] = '身',
        [0x8FE3] = '上',
        [0x8EF1] = '首',
        [0x93AA] = '頭',
        [0x8DB6] = '左',
        [0x8CA8] = '肩',
        [0x8945] = '右',
        [0x9872] = '腕',
        [0x9549] = '肘',
        [0x8EE8] = '手',
        [0x91AB] = '足',
        [0x9547] = '膝',
        [0x90E6] = '先',
        [0x8E77] = '指',
        [0x906C] = '人',
        [0x8DB7] = '差',
        [0x9286] = '中',
        [0x96F2] = '薬',
        [0x8FAC] = '小',
        [0x96DA] = '目',
        [0x97BC] = '両',
        [0x94FB] = '眉',
        [0x8CFB] = '口',
        [0x94AF] = '髪',
        [0x914F] = '前',
        [0x8CE3] = '後',
        [0x89A1] = '横',
        [0x8FCE] = '笑',
        [0x937B] = '怒',
        [0x8DA2] = '困',
        [0x8BC1] = '驚',
        [0x94DF] = '悲',
        [0x8AEC] = '喜',
        [0x95C2] = '閉',
        [0x8A4A] = '開',
        [0x90E3] = '舌',
        [0x8E95] = '歯',
        [0x8AE7] = '顔',
        [0x91CC] = '体',
        [0x959E] = '服',
        [0x88DF] = '衣',
        [0x8C43] = '靴',
        [0x8D98] = '腰',
        [0x8BB9] = '胸',
        [0x95A0] = '腹',
        [0x9477] = '背',
        [0x904B] = '尻',
        [0x94F6] = '尾',
        [0x8EA8] = '耳',
        [0x8948] = '羽',
        [0x9783] = '翼',
        [0x9658] = '帽',
        [0x8FFC] = '飾',
        [0x91D1] = '帯',
        [0x8BDD] = '襟',
        [0x91B3] = '袖',
        [0x909E] = '裾',
        [0x8E8B] = '視',
        [0x90FC] = '線',
        [0x93B5] = '瞳',
        [0x8CF5] = '光',
        [0x8965] = '影',
        [0x90D4] = '赤',
        [0x90C2] = '青',
        [0x9492] = '白',
        [0x8D95] = '黒',
        [0x89A9] = '黄',
        [0x97CE] = '緑',
        [0x8AD4] = '間',
        [0x91B1] = '続',
        [0x8EB2] = '軸',
        [0x9D80] = '捩',
        [0x95E2] = '補',
        [0x8F95] = '助',
        [0x925B] = '端',
        [0x95EA] = '母',
        [0x8F80] = '準',
        [0x94F5] = '備',
        [0x955C] = '表',
        [0x8FEE] = '情',
        [0x8BC8] = '曲',
        [0x92BC] = '直',
        [0x93AE] = '動',
    };

    /// <summary>
    /// Decodes text bytes that may be UTF-8 (with or without BOM) or Shift-JIS (CP932),
    /// used for <c>.vpd</c> text pose files.
    /// </summary>
    public static string DecodeAutoUtf8OrShiftJis(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return string.Empty;

        // Explicit UTF-8 BOM
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes[3..]);

        // Try strict UTF-8 first (rejects invalid sequences like typical Shift-JIS multibyte pairs).
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Decode(bytes);
        }
    }

    /// <summary>
    /// Decodes a null-terminated or fixed-length Shift-JIS byte span into a managed UTF-16 string.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var nullIdx = bytes.IndexOf((byte)0);
        if (nullIdx >= 0)
            bytes = bytes[..nullIdx];

        if (bytes.IsEmpty)
            return string.Empty;

        if (RuntimeCp932 is not null)
            return RuntimeCp932.GetString(bytes);

        var sb = new StringBuilder(bytes.Length);
        var i = 0;
        while (i < bytes.Length)
        {
            var b1 = bytes[i];
            if (b1 < 0x80)
            {
                sb.Append((char)b1);
                i++;
                continue;
            }

            // Half-width Katakana (0xA1..0xDF -> U+FF61..U+FF9F)
            if (b1 is >= 0xA1 and <= 0xDF)
            {
                sb.Append((char)(0xFF61 + (b1 - 0xA1)));
                i++;
                continue;
            }

            // Double-byte Shift-JIS sequence
            if (((b1 is >= 0x81 and <= 0x9F) || (b1 is >= 0xE0 and <= 0xFC)) && i + 1 < bytes.Length)
            {
                var b2 = bytes[i + 1];
                i += 2;
                sb.Append(DecodeDoubleByte(b1, b2));
                continue;
            }

            sb.Append('?');
            i++;
        }

        return sb.ToString();
    }

    private static char DecodeDoubleByte(byte b1, byte b2)
    {
        // Full-width digits '０'..'９' (0x824F..0x8258)
        if (b1 == 0x82 && b2 is >= 0x4F and <= 0x58)
            return (char)('０' + (b2 - 0x4F));

        // Full-width uppercase Latin 'Ａ'..'Ｚ' (0x8260..0x8279)
        if (b1 == 0x82 && b2 is >= 0x60 and <= 0x79)
            return (char)('Ａ' + (b2 - 0x60));

        // Full-width lowercase Latin 'ａ'..'ｚ' (0x8281..0x829A)
        if (b1 == 0x82 && b2 is >= 0x81 and <= 0x9A)
            return (char)('ａ' + (b2 - 0x81));

        // Hiragana 'ぁ'..'ん' (0x829F..0x82F1 -> U+3041..U+3093)
        if (b1 == 0x82 && b2 is >= 0x9F and <= 0xF1)
            return (char)(0x3041 + (b2 - 0x9F));

        // Katakana 'ァ'..'ヶ' (0x8340..0x8396, skipping 0x7F)
        if (b1 == 0x83 && b2 is >= 0x40 and <= 0x96 && b2 != 0x7F)
        {
            var idx = b2 < 0x7F ? (b2 - 0x40) : (b2 - 0x41);
            return (char)(0x30A1 + idx);
        }

        var code = (ushort)((b1 << 8) | b2);
        if (KanjiTable.TryGetValue(code, out var ch))
            return ch;

        return '?';
    }

    private static Encoding? TryGetRuntimeCp932()
    {
        try
        {
            return Encoding.GetEncoding(932);
        }
        catch
        {
            return null;
        }
    }
}
