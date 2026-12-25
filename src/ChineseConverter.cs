using System;
using System.Runtime.InteropServices;
using System.Text;

namespace AnimeRenamer
{
    /// <summary>繁↔简转换，直接用 Windows 自带的 LOCALE 映射（不依赖任何外部词表）。</summary>
    public static class ChineseConverter
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int LCMapStringEx(string locale, uint flags, string src, int srcLen,
            StringBuilder dst, int dstLen, IntPtr version, IntPtr reserved, IntPtr sortHandle);

        const uint LCMAP_SIMPLIFIED_CHINESE = 0x02000000;
        const uint LCMAP_TRADITIONAL_CHINESE = 0x04000000;

        public static string ToSimplified(string s)
        {
            return Convert(s, LCMAP_SIMPLIFIED_CHINESE);
        }

        public static string ToTraditional(string s)
        {
            return Convert(s, LCMAP_TRADITIONAL_CHINESE);
        }

        static string Convert(string s, uint flag)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            try
            {
                StringBuilder sb = new StringBuilder(s.Length * 2 + 16);
                int n = LCMapStringEx("zh-CN", flag, s, s.Length, sb, sb.Capacity, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (n <= 0) return s;
                return sb.ToString(0, n);
            }
            catch
            {
                return s;
            }
        }

        /// <summary>这段文字是不是繁体（转成简体后不一样就是）。</summary>
        public static bool HasTraditional(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return !string.Equals(ToSimplified(s), s, StringComparison.Ordinal);
        }
    }
}
