// .NET Framework 4.8 polyfill：现代 C# 语法依赖的编译期类型与缺失 BCL API。
// 语言版本由编译器（Roslyn）决定，net48 + LangVersion=latest 即可使用
// record / required / init / 集合表达式等，仅需补齐以下标记类型。

namespace System.Runtime.CompilerServices
{
    /// <summary>init 访问器所需（.NET 5+ 自带，net48 补齐）。</summary>
    public static class IsExternalInit
    {
    }

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
    public sealed class RequiredMemberAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Constructor)]
    public sealed class SetsRequiredMembersAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.All)]
    public sealed class CompilerFeatureRequiredAttribute : Attribute
    {
        public CompilerFeatureRequiredAttribute(string featureName)
        {
            FeatureName = featureName;
        }

        public string FeatureName { get; }

        public bool IsOptional { get; set; }
    }
}

namespace System
{
    /// <summary>.NET 5+ 的 Convert.FromHexString（net48 补齐：手动解码）。</summary>
    public static partial class ConvertPolyfill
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

        private static int HexVal(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1
        };
    }
}
