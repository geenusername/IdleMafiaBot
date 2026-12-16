using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    static class WhaleLook
    {

        static readonly Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {

            { "D4AF37", "38B6E8" }, { "E2BD45", "5CC6F2" }, { "F6E9C0", "D2F0FF" }, { "947A26", "1F6E99" }, { "F3DFA2", "B8E4FA" },
            { "ECD06A", "7FD4F7" }, { "E8C04A", "4FBFEE" }, { "B38F2B", "2A8BBF" }, { "D9C48A", "9CCFEA" }, { "B9A46C", "6FA9C8" },
            { "A88B2E", "2E86B5" }, { "FBEFBD", "DDF4FF" }, { "FFF8E6", "EEF9FF" }, { "D8C79A", "A9D3E8" }, { "D4AC34", "D4AC34" },
            { "E3B53C", "4FBFEE" }, { "E0B84A", "5CC6F2" }, { "C9A24A", "2E9AD0" }, { "C9956A", "6FB3D6" },

            { "3A3014", "123A52" }, { "1C180D", "0A1E2C" }, { "2A2213", "0F2B3E" }, { "3A3119", "1A3A50" }, { "2A2416", "12283A" },
            { "33291A", "143246" }, { "18160F", "08192A" },

            { "000000", "01070C" }, { "101011", "07121B" }, { "0A0A0B", "040C13" }, { "070708", "040C13" }, { "0D0D0E", "050E16" },
            { "1A1A1C", "0D1C28" }, { "212123", "11222F" }, { "262628", "142838" }, { "2F2F32", "1A3144" }, { "2C2C2F", "1B3245" },
            { "222225", "152737" }, { "17171B", "0B1924" }, { "111113", "07131C" }, { "17161A", "0B1822" }, { "0F0F12", "06111A" },
            { "141414", "06121B" }, { "1C1C1F", "0F2030" }, { "161618", "0C1A26" }, { "141416", "0A1722" }, { "2A2A2E", "18303F" },
            { "26262A", "152A3A" }, { "38383D", "22394C" }, { "2A2A2D", "172E3E" }, { "202023", "10212E" }, { "1E1E21", "0F1F2C" },
            { "1A1A1D", "0D1C28" },

            { "E8E2D0", "E1EEF6" }, { "A8A292", "8FA8BA" }, { "6F6B61", "597084" }, { "8A857A", "6F889A" }, { "D9D3C1", "C8DCE8" },
        };

        static readonly Regex Hex = new Regex("#([0-9A-Fa-f]{2})?([0-9A-Fa-f]{6})\\b");

        internal static string Colour(string hex)
        {
            return Hex.Replace(hex, m => { string to; return Map.TryGetValue(m.Groups[2].Value, out to) ? "#" + m.Groups[1].Value + to : m.Value; });
        }

        internal static string Recolour(string xaml)
        {
            xaml = Colour(xaml);

            xaml = xaml.Replace("M35,28 L35,42 M31,31.5 L37,31.5 M31,38.5 L37,38.5", "M29,31 A7,7 0 0 1 35,27");
            xaml = xaml.Replace("M105,88 L108.5,97 L117.5,100.5 L108.5,104 L105,113 L101.5,104 L92.5,100.5 L101.5,97 Z", "M99,100.5 A6,6 0 1 1 111,100.5 A6,6 0 1 1 99,100.5 Z");
            return xaml;
        }
    }
}
