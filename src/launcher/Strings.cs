using System.Globalization;

namespace Rewind
{
    // Italian and English texts, side by side where they are used; Italian when Windows is.
    static class T
    {
        public static bool Italian = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "it";

        // Decimal comma or point, to go with the language.
        public static CultureInfo Culture { get { return CultureInfo.GetCultureInfo(Italian ? "it-IT" : "en-US"); } }

        public static string L(string italian, string english) { return Italian ? italian : english; }
    }
}
