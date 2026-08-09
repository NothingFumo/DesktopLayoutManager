using DesktopLayoutManager.Core.Services;

namespace DesktopLayoutManager.Tests;

public class NameNormalizerTests
{
    [Theory]
    [InlineData("Microsoft Edge.lnk", "Microsoft Edge")]
    [InlineData("腾讯QQ.lnk", "腾讯QQ")]
    [InlineData("Counter-Strike 2.url", "Counter-Strike 2")]
    [InlineData("漏洞挖掘实战指南.md", "漏洞挖掘实战指南")]
    [InlineData("K哥2024 互联网中大厂JAVA面试真题汇总(2).docx", "K哥2024 互联网中大厂JAVA面试真题汇总(2)")]
    [InlineData("geek.exe", "geek")]
    public void 归一化_去除扩展名(string input, string expected)
    {
        Assert.Equal(expected, NameNormalizer.Normalize(input));
    }

    [Theory]
    [InlineData("Microsoft Edge.lnk", "Microsoft Edge")]
    [InlineData("Steam.lnk", "steam")]
    [InlineData("wechat", "wechat")]
    public void 匹配_忽略扩展名与大小写(string a, string b)
    {
        Assert.True(NameNormalizer.Matches(a, b));
    }

    [Fact]
    public void 匹配_CLSID映射本地化显示名()
    {
        const string clsid = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        Assert.Equal("此电脑", NameNormalizer.Normalize(clsid));
        Assert.True(NameNormalizer.Matches(clsid, "此电脑"));
        Assert.False(NameNormalizer.Matches(clsid, "回收站"));
        Assert.Equal("回收站", NameNormalizer.Normalize("::{645FF040-5081-101B-9F08-00AA002F954E}"));
        Assert.Equal("控制面板", NameNormalizer.Normalize("::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}"));
    }

    [Theory]
    [InlineData("2024.1", "2024.1")]   // 文件夹带点：两边同归一化仍匹配
    [InlineData("v1.2", "v1.2")]
    public void 匹配_带点文件夹名两侧一致(string a, string b)
    {
        Assert.True(NameNormalizer.Matches(a, b));
    }

    [Fact]
    public void 匹配_不同图标不误配()
    {
        Assert.False(NameNormalizer.Matches("Steam.lnk", "Steam 2.lnk"));
        Assert.False(NameNormalizer.Matches("a.lnk", "b.lnk"));
    }

    [Fact]
    public void 版本号小数点不被当扩展名()
    {
        // IDA Professional 9.3：.3 是版本号不是扩展名
        Assert.Equal("IDA Professional 9.3", NameNormalizer.Normalize("IDA Professional 9.3"));
        Assert.True(NameNormalizer.Matches("IDA Professional 9.3.lnk", "IDA Professional 9.3"));
    }
}
