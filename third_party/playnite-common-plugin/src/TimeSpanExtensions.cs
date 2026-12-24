using System;
using System.Text.RegularExpressions;

namespace CommonPlugin
{
    public static class TimeSpanExtensions
    {
        // https://stackoverflow.com/a/66831231
        public static TimeSpan ToTimeSpan(this string timeSpanString)
        {
            bool isNegative = timeSpanString.StartsWith("-"); // "-1:2:3" is true
            var digitsString = Regex.Replace(timeSpanString, "[^0-9]", " "); // "-1:2:3" to " 1 2 3" 
            var s = digitsString.Split(' ', (char)StringSplitOptions.RemoveEmptyEntries); // "1","2","3"

            int days = 0;
            int hours = 0;
            int minutes = 0;
            int seconds = 0;

            switch (s.Length)
            {
                case 1:
                    hours = int.Parse(s[0]);
                    break;

                case 2:
                    hours = int.Parse(s[0]);
                    minutes = int.Parse(s[1]);
                    break;

                case 3:
                    hours = int.Parse(s[0]);
                    minutes = int.Parse(s[1]);
                    seconds = int.Parse(s[2]);
                    break;

                case 4:
                    days = int.Parse(s[0]);
                    hours = int.Parse(s[1]);
                    minutes = int.Parse(s[2]);
                    seconds = int.Parse(s[3]);
                    break;

                default:
                    return new TimeSpan();
            }

            if (isNegative)
            {
                return new TimeSpan(-days, -hours, -minutes, -seconds);
            }
            else
            {
                return new TimeSpan(days, hours, minutes, seconds);
            }
        }
    }
}
