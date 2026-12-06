using System;
using System.Collections.Generic;
using System.Globalization;

namespace SunBright
{
    public static class Lang
    {
        private static bool _isRu = DetectSystemRussian();

        public static bool IsRussian
        {
            get { return _isRu; }
        }

        public static void ApplyPreference(string pref)
        {
            if (string.Equals(pref, "ru", StringComparison.OrdinalIgnoreCase))
            {
                _isRu = true;
            }
            else if (string.Equals(pref, "en", StringComparison.OrdinalIgnoreCase))
            {
                _isRu = false;
            }
            else
            {
                _isRu = DetectSystemRussian();
            }
        }

        private static bool DetectSystemRussian()
        {
            try
            {
                string code = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                return string.Equals(code, "ru", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string S(string ru, string en)
        {
            return _isRu ? ru : en;
        }

        public static string F(string ruFmt, string enFmt, params object[] args)
        {
            return string.Format(_isRu ? ruFmt : enFmt, args);
        }
    }
}
