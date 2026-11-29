// net48 缺失 BCL API 的集中兼容层（编译器支持现代语法，运行时 API 在此补齐）。

namespace DesktopLayoutManager.Core.Compat
{
    /// <summary>BitConverter 的 Span 重载与位转换（.NET Core 2.1+ API，net48 补齐）。</summary>
    public static class BitConverterPolyfill
    {
        public static int ToInt32(ReadOnlySpan<byte> value)
            => BitConverter.ToInt32(value.ToArray(), 0);

        public static uint ToUInt32(ReadOnlySpan<byte> value)
            => BitConverter.ToUInt32(value.ToArray(), 0);

        public static ushort ToUInt16(ReadOnlySpan<byte> value)
            => BitConverter.ToUInt16(value.ToArray(), 0);

        public static long ToInt64(ReadOnlySpan<byte> value)
            => BitConverter.ToInt64(value.ToArray(), 0);

        public static ulong ToUInt64(ReadOnlySpan<byte> value)
            => BitConverter.ToUInt64(value.ToArray(), 0);

        public static float Int32BitsToSingle(int value)
            => BitConverter.ToSingle(BitConverter.GetBytes(value), 0);

        public static int SingleToUInt32Bits(float value)
            => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    }

    /// <summary>Convert.FromHexString/ToHexString（.NET 5+，net48 补齐）。</summary>
    public static class ConvertPolyfill
    {
        public static byte[] FromHexString(string s)
        {
            if (s == null)
            {
                throw new ArgumentNullException(nameof(s));
            }

            if (s.Length % 2 != 0)
            {
                throw new FormatException("十六进制长度必须为偶数。");
            }

            var result = new byte[s.Length / 2];
            for (int i = 0; i < result.Length; i++)
            {
                int hi = HexVal(s[i * 2]);
                int lo = HexVal(s[i * 2 + 1]);
                if (hi < 0 || lo < 0)
                {
                    throw new FormatException("包含非十六进制字符。");
                }

                result[i] = (byte)((hi << 4) | lo);
            }

            return result;
        }

        public static string ToHexString(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
            {
                sb.Append(b.ToString("X2"));
            }

            return sb.ToString();
        }

        private static int HexVal(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1
        };
    }

    /// <summary>Dictionary.TryAdd（.NET Core 2.0+，net48 补齐为扩展方法）。</summary>
    public static class DictionaryExtensions
    {
        public static bool TryAddPolyfill<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, TValue value)
            where TKey : notnull
        {
            if (dictionary.ContainsKey(key))
            {
                return false;
            }

            dictionary.Add(key, value);
            return true;
        }
    }
}
