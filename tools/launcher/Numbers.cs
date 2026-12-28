// Writes numbers, dates, prices and units in letters, in the five languages of Perlia: "18h45" becomes "dix-huit heures
// quarante-cinq". The natural voices (see Natural.cs) learned to read from texts without digits, and say anything instead.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Perlia
{
    static class Numbers
    {
        // ---- What changes from one language to another ----

        abstract class Tongue
        {
            public string Comma, Point, Minus, Percent, To, Degrees, Over, Squared, Cubed, Power, Per, Hour;
            public string[] Months, Digits;
            public string Number;                                    // as a pattern, separators included
            public Dictionary<string, string[]> Units, Moneys;       // the sign -> one, several, "f" if feminine; a money also has its cents
            public Dictionary<string, string> Signs, Shorts;
            public string[] Parts;                                   // half, third, quarter, then several quarters
            public bool OneByOne;                                    // decimals are said digit by digit

            public abstract string Whole(long n, bool feminine);     // before a noun
            public virtual string Alone(long n) { return Whole(n, false); }
            public virtual string Year(int n) { return Alone(n); }
            public abstract string Rank(long n, string mark);        // "2e", "3rd"; null if this mark does not make one
            public virtual string Day(int n, string before) { return Alone(n); }
            public virtual bool Feminine(string word) { return false; }
            public abstract string Clock(int hour, int minute, bool named);  // "named": the hour is already said to be one
            public virtual string Date(int day, int month, string year, string before)
            {
                return Day(day, before) + " " + Months[month - 1] + (year == null ? "" : " " + Year(int.Parse(year)));
            }
        }

        static Dictionary<string, string[]> Table(string lines)
        {
            return lines.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split('=')).ToDictionary(p => p[0], p => p[1].Split('/'));
        }

        static Dictionary<string, string> Pairs(string lines)
        {
            return lines.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).ToDictionary(l => l.Substring(0, l.LastIndexOf('=')), l => l.Substring(l.LastIndexOf('=') + 1));
        }

        // Thousands apart: "say" gets each group of three digits, with its rank.
        static string Groups(long n, Func<int, int, string> say, string between = " ")
        {
            var parts = new List<string>();
            for (int rank = 0; n > 0; rank++, n /= 1000) if (n % 1000 > 0) parts.Insert(0, say((int)(n % 1000), rank));
            return string.Join(between, parts);
        }

        sealed class French : Tongue
        {
            // Seventy and ninety have a simpler name in Belgium and in Switzerland.
            public static bool Simple = Regex.IsMatch(CultureInfo.InstalledUICulture.Name + " " + CultureInfo.CurrentCulture.Name, "fr-(BE|CH|LU)");
            static readonly string[] small = "zéro un deux trois quatre cinq six sept huit neuf dix onze douze treize quatorze quinze seize dix-sept dix-huit dix-neuf".Split(' ');
            static readonly string[] tens = "x x vingt trente quarante cinquante soixante septante quatre-vingt nonante".Split(' ');
            static readonly HashSet<string> women = new HashSet<string>(("heure minute seconde journée semaine année fois personne page ligne image question réponse étape tasse cuillère pincée tranche gousse feuille part portion " +
                "bouteille boîte pièce chambre chose femme fille voiture maison ville rue place photo vidéo chanson phrase lettre partie série saison équipe victoire voix langue carte table colonne cellule touche fenêtre version tonne livre " +
                "calorie once option solution méthode règle raison idée tâche liste note douzaine centaine dizaine cuillerée noix pomme carotte tomate courgette échalote orange branche").Split(' '));

            public French()
            {
                Comma = "virgule"; Point = "point"; Minus = "moins"; Percent = "pour cent"; To = "à"; Degrees = "degré/degrés"; Over = "sur"; Squared = "au carré"; Cubed = "au cube"; Power = "puissance"; Per = "par";
                Months = "janvier février mars avril mai juin juillet août septembre octobre novembre décembre".Split(' ');
                Digits = small; Hour = "h";
                Number = @"\d{1,3}(?:[ .]\d{3})+(?!\d)(?:,\d+)?|\d+(?:,\d+)?";
                Parts = new[] { "un demi", "un tiers", "un quart", "quarts" };
                Units = Table("km/h=kilomètre à l’heure/kilomètres à l’heure;km²=kilomètre carré/kilomètres carrés;m²=mètre carré/mètres carrés;m2=mètre carré/mètres carrés;cm²=centimètre carré/centimètres carrés;m³=mètre cube/mètres cubes;cm³=centimètre cube/centimètres cubes;m/s=mètre par seconde/mètres par seconde;" +
                    "km=kilomètre/kilomètres;m=mètre/mètres;cm=centimètre/centimètres;mm=millimètre/millimètres;kg=kilo/kilos;g=gramme/grammes;mg=milligramme/milligrammes;t=tonne/tonnes/f;l=litre/litres;L=litre/litres;dl=décilitre/décilitres;cl=centilitre/centilitres;ml=millilitre/millilitres;mL=millilitre/millilitres;ha=hectare/hectares;j=jour/jours;" +
                    "kWh=kilowattheure/kilowattheures;kW=kilowatt/kilowatts;MW=mégawatt/mégawatts;W=watt/watts;V=volt/volts;A=ampère/ampères;Hz=hertz/hertz;kHz=kilohertz/kilohertz;MHz=mégahertz/mégahertz;GHz=gigahertz/gigahertz;dB=décibel/décibels;kcal=kilocalorie/kilocalories/f;" +
                    "To=téraoctet/téraoctets;Go=gigaoctet/gigaoctets;Mo=mégaoctet/mégaoctets;Ko=kilooctet/kilooctets;ko=kilooctet/kilooctets;Gio=gibioctet/gibioctets;Mio=mébioctet/mébioctets;px=pixel/pixels;min=minute/minutes/f;s=seconde/secondes/f;ms=milliseconde/millisecondes/f;cv=cheval/chevaux;ch=cheval/chevaux");
                Moneys = Table("€=euro/euros/centimes;EUR=euro/euros/centimes;$=dollar/dollars/cents;USD=dollar/dollars/cents;£=livre/livres/pence;CHF=franc suisse/francs suisses/centimes;k€=mille euros/mille euros/;M€=million d’euros/millions d’euros/;Md€=milliard d’euros/milliards d’euros/");
                Signs = Pairs("&=et;+=plus;×=fois;÷=divisé par;<=inférieur à;>=supérieur à;≤=inférieur ou égal à;≥=supérieur ou égal à;≈=environ;±=plus ou moins;@=arobase;π=pi;√=racine de;§=paragraphe;‰=pour mille");
                Shorts = Pairs(@"M\.(?= \p{Lu})=Monsieur;Mme=Madame;Mlle=Mademoiselle;Dr\.?(?= \p{Lu})=Docteur;etc\.=et cetera.;p\. ?ex\.=par exemple;c\.-à-d\.=c’est-à-dire;av\. J\.-C\.=avant Jésus-Christ;apr?\. J\.-C\.=après Jésus-Christ;env\.=environ;[nN]°=numéro ;[nN]os=numéros;vs\.?=contre;tél\.=téléphone;max\.=maximum;(?<!\d ?)[mM]in\.=minimum;St-=Saint-;Ste-=Sainte-");
            }

            static string Tens(int n, bool feminine)
            {
                string one = feminine ? "une" : "un";
                if (n < 20) return n == 1 ? one : small[n];
                int ten = n / 10, rest = n % 10;
                if (!Simple && (ten == 7 || ten == 9)) { ten--; rest += 10; }
                if (rest == 0) return ten == 8 ? "quatre-vingts" : tens[ten];
                if ((rest == 1 || rest == 11) && ten != 8) return tens[ten] + " et " + (rest == 1 ? one : "onze");
                return tens[ten] + "-" + (rest == 1 ? one : small[rest]);
            }

            static string Hundreds(int n, bool feminine, bool last)
            {
                int hundred = n / 100, rest = n % 100;
                var text = hundred == 0 ? "" : (hundred > 1 ? small[hundred] + " " : "") + (hundred > 1 && rest == 0 && last ? "cents" : "cent");
                if (rest > 0) text += (text.Length > 0 ? " " : "") + (last ? Tens(rest, feminine) : Regex.Replace(Tens(rest, false), "vingts$", "vingt"));
                return text;
            }

            public override string Whole(long n, bool feminine)
            {
                if (n == 0) return small[0];
                return Groups(n, (g, rank) => rank == 0 ? Hundreds(g, feminine, true) : rank == 1 ? (g == 1 ? "" : Hundreds(g, false, false) + " ") + "mille"
                    : Hundreds(g, false, true) + " " + new[] { "million", "milliard", "billion" }[rank - 2] + (g > 1 ? "s" : ""));
            }

            public override string Rank(long n, string mark)
            {
                if (mark == "er") return n == 1 ? "premier" : null;
                if (mark == "re" || mark == "ère") return n == 1 ? "première" : null;
                if (!Regex.IsMatch(mark, "^(e|è|ème|eme|ième)s?$")) return null;
                var words = Whole(n, false);
                if (words.EndsWith("neuf")) words = words.Substring(0, words.Length - 1) + "v";
                else if (words.EndsWith("cinq")) words += "u";
                else words = Regex.Replace(words, "(e|(?<=vingt|cent)s)$", "");
                return words + "ième" + (mark.EndsWith("s") ? "s" : "");
            }

            public override string Day(int n, string before) { return n == 1 ? "premier" : Alone(n); }
            public override bool Feminine(string word) { return women.Contains(Regex.Replace(word, "s$", "")) || women.Contains(word); }
            public override string Clock(int hour, int minute, bool named) { return Whole(hour, true) + (hour > 1 ? " heures" : " heure") + (minute == 0 ? "" : " " + Whole(minute, true)); }
        }

        sealed class English : Tongue
        {
            static readonly string[] small = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen".Split(' ');
            static readonly string[] tens = "x x twenty thirty forty fifty sixty seventy eighty ninety".Split(' ');

            public English()
            {
                Comma = "point"; Point = "point"; Minus = "minus"; Percent = "percent"; To = "to"; Degrees = "degree/degrees"; Over = "over"; Squared = "squared"; Cubed = "cubed"; Power = "to the power of"; Per = "per";
                Months = "January February March April May June July August September October November December".Split(' ');
                Digits = small; OneByOne = true;
                Number = @"\d{1,3}(?:,\d{3})+(?!\d)(?:\.\d+)?|\d+(?:\.\d+)?";
                Parts = new[] { "one half", "one third", "one quarter", "quarters" };
                Units = Table("km/h=kilometer per hour/kilometers per hour;mph=mile per hour/miles per hour;km²=square kilometer/square kilometers;m²=square meter/square meters;m2=square meter/square meters;cm²=square centimeter/square centimeters;m³=cubic meter/cubic meters;cm³=cubic centimeter/cubic centimeters;m/s=meter per second/meters per second;" +
                    "km=kilometer/kilometers;m=meter/meters;cm=centimeter/centimeters;mm=millimeter/millimeters;kg=kilogram/kilograms;g=gram/grams;mg=milligram/milligrams;t=ton/tons;l=liter/liters;L=liter/liters;dl=deciliter/deciliters;cl=centiliter/centiliters;ml=milliliter/milliliters;mL=milliliter/milliliters;ha=hectare/hectares;ft=foot/feet;lb=pound/pounds;lbs=pound/pounds;oz=ounce/ounces;" +
                    "kWh=kilowatt hour/kilowatt hours;kW=kilowatt/kilowatts;MW=megawatt/megawatts;W=watt/watts;V=volt/volts;A=amp/amps;Hz=hertz/hertz;kHz=kilohertz/kilohertz;MHz=megahertz/megahertz;GHz=gigahertz/gigahertz;dB=decibel/decibels;kcal=kilocalorie/kilocalories;" +
                    "TB=terabyte/terabytes;GB=gigabyte/gigabytes;MB=megabyte/megabytes;KB=kilobyte/kilobytes;kB=kilobyte/kilobytes;GiB=gibibyte/gibibytes;MiB=mebibyte/mebibytes;px=pixel/pixels;min=minute/minutes;s=second/seconds;ms=millisecond/milliseconds;h=hour/hours");
                Moneys = Table("€=euro/euros/cents;EUR=euro/euros/cents;$=dollar/dollars/cents;USD=dollar/dollars/cents;£=pound/pounds/pence;CHF=Swiss franc/Swiss francs/");
                Signs = Pairs("&=and;+=plus;×=times;÷=divided by;<=less than;>=greater than;≤=at most;≥=at least;≈=about;±=plus or minus;@=at;π=pi;√=square root of;§=section;‰=per thousand");
                Shorts = Pairs(@"Mr\.?=Mister;Mrs\.?=Missus;Dr\.?(?= \p{Lu})=Doctor;etc\.=et cetera.;e\.g\.,?=for example,;i\.e\.,?=that is,;vs\.?=versus;approx\.=approximately;[nN]o\.(?= \d)=number;St\.(?= \p{Lu})=Saint");
            }

            static string Tens(int n) { return n < 20 ? small[n] : tens[n / 10] + (n % 10 > 0 ? "-" + small[n % 10] : ""); }

            public override string Whole(long n, bool feminine)
            {
                if (n == 0) return small[0];
                return Groups(n, (g, rank) =>
                {
                    var text = g < 100 ? "" : small[g / 100] + " hundred";
                    if (g % 100 > 0) text += (text.Length > 0 ? " and " : "") + Tens(g % 100);
                    return text + new[] { "", " thousand", " million", " billion", " trillion" }[rank];
                });
            }

            public override string Year(int n)
            {
                if (n < 1100 || n > 2099 || n >= 2000 && n < 2010) return Alone(n);
                return Tens(n / 100) + " " + (n % 100 == 0 ? "hundred" : n % 100 < 10 ? "oh " + small[n % 100] : Tens(n % 100));
            }

            public override string Rank(long n, string mark)
            {
                if (!Regex.IsMatch(mark, "^(st|nd|rd|th)$")) return null;
                var words = Whole(n, false);
                var last = Regex.Match(words, "[a-z]+$").Value;
                var odd = Pairs("one=first;two=second;three=third;five=fifth;eight=eighth;nine=ninth;twelve=twelfth");
                return words.Substring(0, words.Length - last.Length) + (odd.ContainsKey(last) ? odd[last] : last.EndsWith("y") ? last.Substring(0, last.Length - 1) + "ieth" : last + "th");
            }

            public override string Date(int day, int month, string year, string before) { return Months[month - 1] + " " + Rank(day, "th") + (year == null ? "" : ", " + Year(int.Parse(year))); }
            public override string Clock(int hour, int minute, bool named) { return Alone(hour) + (minute == 0 ? named ? "" : " o’clock" : minute < 10 ? " oh " + small[minute] : " " + Tens(minute)); }
        }

        sealed class Dutch : Tongue
        {
            static readonly string[] small = "nul een twee drie vier vijf zes zeven acht negen tien elf twaalf dertien veertien vijftien zestien zeventien achttien negentien".Split(' ');
            static readonly string[] tens = "x x twintig dertig veertig vijftig zestig zeventig tachtig negentig".Split(' ');

            public Dutch()
            {
                Comma = "komma"; Point = "punt"; Minus = "min"; Percent = "procent"; To = "tot"; Degrees = "graad/graden"; Over = "op"; Squared = "kwadraat"; Cubed = "tot de derde"; Power = "tot de macht"; Per = "per"; Hour = "u(?:ur)?";
                Months = "januari februari maart april mei juni juli augustus september oktober november december".Split(' ');
                Digits = small.Select(d => d == "een" ? "één" : d).ToArray();
                Number = @"\d{1,3}(?:[ .]\d{3})+(?!\d)(?:,\d+)?|\d+(?:,\d+)?";
                Parts = new[] { "een half", "een derde", "een kwart", "kwart" };
                Units = Table("km/h=kilometer per uur/kilometer per uur;km/u=kilometer per uur/kilometer per uur;km²=vierkante kilometer/vierkante kilometer;m²=vierkante meter/vierkante meter;m2=vierkante meter/vierkante meter;cm²=vierkante centimeter/vierkante centimeter;m³=kubieke meter/kubieke meter;cm³=kubieke centimeter/kubieke centimeter;m/s=meter per seconde/meter per seconde;" +
                    "km=kilometer/kilometer;m=meter/meter;cm=centimeter/centimeter;mm=millimeter/millimeter;kg=kilo/kilo;g=gram/gram;mg=milligram/milligram;t=ton/ton;l=liter/liter;L=liter/liter;dl=deciliter/deciliter;cl=centiliter/centiliter;ml=milliliter/milliliter;mL=milliliter/milliliter;ha=hectare/hectare;" +
                    "kWh=kilowattuur/kilowattuur;kW=kilowatt/kilowatt;MW=megawatt/megawatt;W=watt/watt;V=volt/volt;A=ampère/ampère;Hz=hertz/hertz;kHz=kilohertz/kilohertz;MHz=megahertz/megahertz;GHz=gigahertz/gigahertz;dB=decibel/decibel;kcal=kilocalorie/kilocalorieën;" +
                    "TB=terabyte/terabyte;GB=gigabyte/gigabyte;MB=megabyte/megabyte;KB=kilobyte/kilobyte;kB=kilobyte/kilobyte;GiB=gibibyte/gibibyte;MiB=mebibyte/mebibyte;px=pixel/pixels;min=minuut/minuten;s=seconde/seconden;ms=milliseconde/milliseconden");
                Moneys = Table("€=euro/euro/cent;EUR=euro/euro/cent;$=dollar/dollar/cent;USD=dollar/dollar/cent;£=pond/pond/pence;CHF=Zwitserse frank/Zwitserse frank/");
                Signs = Pairs("&=en;+=plus;×=maal;÷=gedeeld door;<=kleiner dan;>=groter dan;≤=hoogstens;≥=minstens;≈=ongeveer;±=plus of min;@=apenstaartje;π=pi;√=wortel van;§=paragraaf;‰=promille");
                Shorts = Pairs(@"bijv\.=bijvoorbeeld;bv\.=bijvoorbeeld;d\.w\.z\.=dat wil zeggen;enz\.=enzovoort.;o\.a\.=onder andere;m\.a\.w\.=met andere woorden;t\.o\.v\.=ten opzichte van;i\.p\.v\.=in plaats van;ca\.=circa;dhr\.=de heer;mevr\.=mevrouw;[nN]r\.(?= ?\d)=nummer;vs\.?=tegen;max\.=maximaal;(?<!\d ?)[mM]in\.=minimaal;a\.u\.b\.=alstublieft");
            }

            static string Tens(int n)
            {
                if (n < 20) return small[n];
                if (n % 10 == 0) return tens[n / 10];
                var one = small[n % 10];
                return one + (one.EndsWith("ee") || one.EndsWith("ie") ? "ën" : "en") + tens[n / 10];
            }

            static string Hundreds(int g) { return (g < 100 ? "" : (g < 200 ? "" : small[g / 100]) + "honderd") + (g % 100 > 0 ? Tens(g % 100) : ""); }

            public override string Whole(long n, bool feminine)
            {
                if (n == 0) return small[0];
                if (n == 1) return "één";
                return Groups(n, (g, rank) => rank == 0 ? Hundreds(g) : rank == 1 ? (g == 1 ? "" : Hundreds(g)) + "duizend" : (g == 1 ? "een" : Hundreds(g)) + " " + new[] { "miljoen", "miljard", "biljoen" }[rank - 2]);
            }

            public override string Year(int n) { return n < 1100 || n > 1999 ? Alone(n) : Tens(n / 100) + "honderd" + (n % 100 > 0 ? " " + (n % 100 == 1 ? "één" : Tens(n % 100)) : ""); }

            public override string Rank(long n, string mark)
            {
                if (!Regex.IsMatch(mark, "^(e|ste|de)$")) return null;
                if (n == 1) return "eerste";
                if (n == 3) return "derde";
                var words = Whole(n, false);
                long rest = n % 100;
                if (rest == 1) return words.Substring(0, words.Length - 3) + "eerste";
                if (rest == 3) return words.Substring(0, words.Length - 4) + "derde";
                return words + (rest == 8 || rest >= 20 || rest == 0 ? "ste" : "de");
            }

            public override string Clock(int hour, int minute, bool named) { return Alone(hour) + " uur" + (minute == 0 ? "" : " " + Alone(minute)); }
        }

        sealed class German : Tongue
        {
            static readonly string[] small = "null ein zwei drei vier fünf sechs sieben acht neun zehn elf zwölf dreizehn vierzehn fünfzehn sechzehn siebzehn achtzehn neunzehn".Split(' ');
            static readonly string[] tens = "x x zwanzig dreißig vierzig fünfzig sechzig siebzig achtzig neunzig".Split(' ');

            public German()
            {
                Comma = "Komma"; Point = "Punkt"; Minus = "minus"; Percent = "Prozent"; To = "bis"; Degrees = "Grad/Grad"; Over = "durch"; Squared = "hoch zwei"; Cubed = "hoch drei"; Power = "hoch"; Per = "pro"; Hour = "Uhr"; OneByOne = true;
                Months = "Januar Februar März April Mai Juni Juli August September Oktober November Dezember".Split(' ');
                Digits = small.Select(d => d == "ein" ? "eins" : d).ToArray();
                Number = @"\d{1,3}(?:[ .]\d{3})+(?!\d)(?:,\d+)?|\d+(?:,\d+)?";
                Parts = new[] { "ein halb", "ein Drittel", "ein Viertel", "Viertel" };
                Units = Table("km/h=Kilometer pro Stunde/Kilometer pro Stunde;km²=Quadratkilometer/Quadratkilometer;m²=Quadratmeter/Quadratmeter;m2=Quadratmeter/Quadratmeter;cm²=Quadratzentimeter/Quadratzentimeter;m³=Kubikmeter/Kubikmeter;cm³=Kubikzentimeter/Kubikzentimeter;m/s=Meter pro Sekunde/Meter pro Sekunde;" +
                    "km=Kilometer/Kilometer;m=Meter/Meter;cm=Zentimeter/Zentimeter;mm=Millimeter/Millimeter;kg=Kilo/Kilo;g=Gramm/Gramm;mg=Milligramm/Milligramm;t=Tonne/Tonnen/f;l=Liter/Liter;L=Liter/Liter;dl=Deziliter/Deziliter;cl=Zentiliter/Zentiliter;ml=Milliliter/Milliliter;mL=Milliliter/Milliliter;ha=Hektar/Hektar;" +
                    "kWh=Kilowattstunde/Kilowattstunden/f;kW=Kilowatt/Kilowatt;MW=Megawatt/Megawatt;W=Watt/Watt;V=Volt/Volt;A=Ampere/Ampere;Hz=Hertz/Hertz;kHz=Kilohertz/Kilohertz;MHz=Megahertz/Megahertz;GHz=Gigahertz/Gigahertz;dB=Dezibel/Dezibel;kcal=Kilokalorie/Kilokalorien/f;" +
                    "TB=Terabyte/Terabyte;GB=Gigabyte/Gigabyte;MB=Megabyte/Megabyte;KB=Kilobyte/Kilobyte;kB=Kilobyte/Kilobyte;GiB=Gibibyte/Gibibyte;MiB=Mebibyte/Mebibyte;px=Pixel/Pixel;min=Minute/Minuten/f;Min.=Minute/Minuten/f;s=Sekunde/Sekunden/f;ms=Millisekunde/Millisekunden/f;PS=P S/P S");
                Moneys = Table("€=Euro/Euro/Cent;EUR=Euro/Euro/Cent;$=Dollar/Dollar/Cent;USD=Dollar/Dollar/Cent;£=Pfund/Pfund/Pence;CHF=Franken/Franken/Rappen");
                Signs = Pairs("&=und;+=plus;×=mal;÷=geteilt durch;<=kleiner als;>=größer als;≤=höchstens;≥=mindestens;≈=ungefähr;±=plus minus;@=at;π=Pi;√=Wurzel aus;§=Paragraf;‰=Promille");
                Shorts = Pairs(@"z\. ?B\.=zum Beispiel;d\. ?h\.=das heißt;usw\.=und so weiter.;u\. ?a\.=unter anderem;bzw\.=beziehungsweise;ca\.=circa;Dr\.=Doktor;[nN]r\.=Nummer;vs\.?=gegen;max\.=maximal;(?<!\d ?)[mM]in\.=minimal;ggf\.=gegebenenfalls;evtl\.=eventuell;inkl\.=inklusive;Std\.=Stunden;v\. ?Chr\.=vor Christus;n\. ?Chr\.=nach Christus");
            }

            static string Tens(int n) { return n < 20 ? small[n] : (n % 10 > 0 ? small[n % 10] + "und" : "") + tens[n / 10]; }
            static string Hundreds(int g) { return (g < 100 ? "" : small[g / 100] + "hundert") + (g % 100 > 0 ? Tens(g % 100) : ""); }

            public override string Whole(long n, bool feminine)
            {
                if (n == 0) return small[0];
                if (n == 1) return feminine ? "eine" : "ein";
                return Groups(n, (g, rank) => rank < 2 ? Hundreds(g) + (rank == 1 ? "tausend" : "")
                    : (g == 1 ? "eine" : Hundreds(g)) + " " + new[] { "Million", "Milliarde", "Billion" }[rank - 2] + (g == 1 ? "" : rank == 3 ? "n" : "en")).Replace("tausend ", "tausend");
            }

            public override string Alone(long n) { var words = Whole(n, false); return n % 100 == 1 ? words + "s" : words; }
            public override string Year(int n) { return n < 1100 || n > 1999 ? Alone(n) : Tens(n / 100) + "hundert" + (n % 100 == 1 ? "eins" : n % 100 > 0 ? Tens(n % 100) : ""); }
            public override string Rank(long n, string mark) { return null; }

            public string Ranked(long n)
            {
                var odd = new Dictionary<long, string> { { 1, "erste" }, { 3, "dritte" }, { 7, "siebte" }, { 8, "achte" } };
                string word;
                long rest = n % 100;
                if (odd.TryGetValue(rest, out word)) return (n > 100 ? Whole(n - rest, false) : "") + word;
                return Whole(n, false) + (rest > 0 && rest < 20 ? "te" : "ste");
            }

            public override string Day(int n, string before) { return Ranked(n) + (Regex.IsMatch(before, @"\b(der|Der|Die|die|das|Das)\s$") ? "" : "n"); }
            public override bool Feminine(string word) { return Regex.IsMatch(word, "^(Stunde|Minute|Sekunde|Woche|Person|Seite|Frage|Stufe|Tasse|Prise|Zeile|Karte|Liste|Regel|Zahl|Antwort|Nacht)$|(ung|heit|keit|ion|schaft)$"); }
            public override string Clock(int hour, int minute, bool named) { return Whole(hour, false) + " Uhr" + (minute == 0 ? "" : " " + Alone(minute)); }
        }

        sealed class Spanish : Tongue
        {
            static readonly string[] small = ("cero uno dos tres cuatro cinco seis siete ocho nueve diez once doce trece catorce quince dieciséis diecisiete dieciocho diecinueve " +
                "veinte veintiuno veintidós veintitrés veinticuatro veinticinco veintiséis veintisiete veintiocho veintinueve").Split(' ');
            static readonly string[] tens = "x x x treinta cuarenta cincuenta sesenta setenta ochenta noventa".Split(' ');
            static readonly string[] hundreds = "x ciento doscientos trescientos cuatrocientos quinientos seiscientos setecientos ochocientos novecientos".Split(' ');

            public Spanish()
            {
                Comma = "coma"; Point = "punto"; Minus = "menos"; Percent = "por ciento"; To = "a"; Degrees = "grado/grados"; Over = "sobre"; Squared = "al cuadrado"; Cubed = "al cubo"; Power = "elevado a"; Per = "por"; Hour = "h";
                Months = "enero febrero marzo abril mayo junio julio agosto septiembre octubre noviembre diciembre".Split(' ');
                Digits = small;
                Number = @"\d{1,3}(?:[ .]\d{3})+(?!\d)(?:,\d+)?|\d+(?:,\d+)?";
                Parts = new[] { "un medio", "un tercio", "un cuarto", "cuartos" };
                Units = Table("km/h=kilómetro por hora/kilómetros por hora;km²=kilómetro cuadrado/kilómetros cuadrados;m²=metro cuadrado/metros cuadrados;m2=metro cuadrado/metros cuadrados;cm²=centímetro cuadrado/centímetros cuadrados;m³=metro cúbico/metros cúbicos;cm³=centímetro cúbico/centímetros cúbicos;m/s=metro por segundo/metros por segundo;" +
                    "km=kilómetro/kilómetros;m=metro/metros;cm=centímetro/centímetros;mm=milímetro/milímetros;kg=kilo/kilos;g=gramo/gramos;mg=miligramo/miligramos;t=tonelada/toneladas/f;l=litro/litros;L=litro/litros;dl=decilitro/decilitros;cl=centilitro/centilitros;ml=mililitro/mililitros;mL=mililitro/mililitros;ha=hectárea/hectáreas/f;" +
                    "kWh=kilovatio hora/kilovatios hora;kW=kilovatio/kilovatios;MW=megavatio/megavatios;W=vatio/vatios;V=voltio/voltios;A=amperio/amperios;Hz=hercio/hercios;kHz=kilohercio/kilohercios;MHz=megahercio/megahercios;GHz=gigahercio/gigahercios;dB=decibelio/decibelios;kcal=kilocaloría/kilocalorías/f;" +
                    "TB=terabyte/terabytes;GB=gigabyte/gigabytes;MB=megabyte/megabytes;KB=kilobyte/kilobytes;kB=kilobyte/kilobytes;GiB=gibibyte/gibibytes;MiB=mebibyte/mebibytes;px=píxel/píxeles;min=minuto/minutos;s=segundo/segundos;ms=milisegundo/milisegundos");
                Moneys = Table("€=euro/euros/céntimos;EUR=euro/euros/céntimos;$=dólar/dólares/centavos;USD=dólar/dólares/centavos;£=libra/libras/peniques;CHF=franco suizo/francos suizos/");
                Signs = Pairs("&=y;+=más;×=por;÷=dividido entre;<=menor que;>=mayor que;≤=como máximo;≥=como mínimo;≈=aproximadamente;±=más o menos;@=arroba;π=pi;√=raíz de;§=párrafo;‰=por mil");
                Shorts = Pairs(@"p\. ?ej\.=por ejemplo;etc\.=etcétera.;Sr\.=Señor;Sra\.=Señora;Dr\.=Doctor;Dra\.=Doctora;aprox\.=aproximadamente;[nN]\.?º=número ;vs\.?=contra;máx\.=máximo;mín\.=mínimo;a\. ?C\.=antes de Cristo;d\. ?C\.=después de Cristo;Ud\.=usted;Uds\.=ustedes");
            }

            static string Tens(int n) { return n < 30 ? small[n] : tens[n / 10] + (n % 10 > 0 ? " y " + small[n % 10] : ""); }
            static string Hundreds(int g) { return g == 100 ? "cien" : (g < 100 ? "" : hundreds[g / 100] + (g % 100 > 0 ? " " : "")) + (g % 100 > 0 ? Tens(g % 100) : ""); }
            static string Short(string words) { return Regex.Replace(words, "veintiuno$", "veintiún").EndsWith("uno") ? words.Substring(0, words.Length - 1) : Regex.Replace(words, "veintiuno$", "veintiún"); }

            public override string Alone(long n)
            {
                if (n == 0) return small[0];
                return Groups(n, (g, rank) => rank == 0 ? Hundreds(g) : rank == 1 ? (g == 1 ? "" : Short(Hundreds(g)) + " ") + "mil"
                    : rank == 2 ? Short(Hundreds(g)) + (g == 1 && n < 2000000 ? " millón" : " millones") : rank == 3 ? (g == 1 ? "" : Short(Hundreds(g)) + " ") + "mil" + (n / 1000000 % 1000 == 0 ? " millones" : "")
                    : Short(Hundreds(g)) + (g == 1 ? " billón" : " billones"));
            }

            public override string Whole(long n, bool feminine) { return feminine ? Regex.Replace(Regex.Replace(Alone(n), "uno$", "una"), "cientos|quinientos", m => m.Value.Substring(0, m.Length - 2) + "as") : Short(Alone(n)); }

            public override string Rank(long n, string mark)
            {
                var ranks = "x primer segundo tercer cuarto quinto sexto séptimo octavo noveno décimo".Split(' ');
                if (!Regex.IsMatch(mark, @"^\.?(º|ª|er|o|a)$")) return null;
                if (n < 1 || n > 10) return Alone(n);
                var word = ranks[n];
                bool woman = mark.EndsWith("ª") || mark.EndsWith("a");
                return woman ? (word.EndsWith("r") ? word : word.Substring(0, word.Length - 1)) + "a" : word.EndsWith("r") && !mark.EndsWith("er") ? word + "o" : word;
            }

            public override string Day(int n, string before) { return n == 1 ? "uno" : Alone(n); }
            public override string Date(int day, int month, string year, string before) { return Day(day, before) + " de " + Months[month - 1] + (year == null ? "" : " de " + Year(int.Parse(year))); }
            public override bool Feminine(string word) { return Regex.IsMatch(word, "(as?|ción|ciones|sión|siones|dad|dades|veces|vez|noches?)$") && !Regex.IsMatch(word, "^(días?|(problem|program|sistem|tem|idiom|clim|map|gram)as?|a|para|cada|hasta|contra)$"); }
            public override string Clock(int hour, int minute, bool named) { return Whole(hour, true) + (minute == 0 ? named ? "" : " horas" : " " + Alone(minute)); }
        }

        static readonly Dictionary<string, Tongue> tongues = new Dictionary<string, Tongue> { { "fr", new French() }, { "en", new English() }, { "nl", new Dutch() }, { "de", new German() }, { "es", new Spanish() } };

        // ---- What does not ----

        static string Spelled(string digits, Tongue say) { return string.Join(" ", digits.Where(char.IsDigit).Select(d => say.Digits[d - '0'])); }

        // A number as it is written, thousands and decimals included.
        static string Say(string number, Tongue say, bool feminine, bool noun)
        {
            char mark = say is English ? '.' : ',';
            var parts = number.Split(mark);
            var digits = Regex.Replace(parts[0], @"\D", "");
            string whole;
            if (digits.Length > 15 || digits.Length > 1 && digits[0] == '0') whole = Spelled(digits, say);
            else if (parts.Length > 1) whole = say.Alone(long.Parse(digits));
            else if (noun) whole = say.Whole(long.Parse(digits), feminine);
            else whole = digits.Length == 4 && number.Length == 4 ? say.Year(int.Parse(digits)) : say.Alone(long.Parse(digits));
            if (parts.Length == 1) return whole;
            var rest = parts[1];
            int zeros = rest.Length - rest.TrimStart('0').Length;
            bool all = say.OneByOne || rest.Length > 3 || zeros == rest.Length;
            return whole + " " + say.Comma + " " + (all ? Spelled(rest, say) : (Spelled(rest.Substring(0, zeros), say) + " " + say.Alone(long.Parse(rest))).Trim());
        }

        static bool One(string number) { return Regex.IsMatch(number, @"^[01]([.,]\d+)?$"); }

        static string Price(string number, string[] money, Tongue say)
        {
            var cents = Regex.Match(number, say is English ? @"\.(\d\d)$" : @",(\d\d)$");
            bool woman = say is French && money[0] == "livre" || say is Spanish && money[0] == "libra";
            if (!cents.Success || money[2].Length == 0) return Say(number, say, woman, true) + " " + (One(number) && !(say is English && number != "1") ? money[0] : money[1]);
            var whole = number.Substring(0, cents.Index);
            int rest = int.Parse(cents.Groups[1].Value);
            if (rest > 0 && whole.Trim('0').Length == 0) return say.Whole(rest, false) + " " + money[2];
            return Say(whole, say, woman, true) + " " + (whole == "1" || whole == "0" && say is French ? money[0] : money[1]) + (rest == 0 ? "" : (say is English ? " and " : say is Spanish ? " con " : " ") + say.Alone(rest) + (say is English ? " " + money[2] : ""));
        }

        static string Choice(IEnumerable<string> signs) { return string.Join("|", signs.OrderByDescending(s => s.Length).Select(Regex.Escape)); }

        static int Roman(string text)
        {
            int sum = 0, last = 0;
            foreach (char c in text.Reverse()) { int v = c == 'I' ? 1 : c == 'V' ? 5 : 10; sum += v < last ? -v : v; last = Math.Max(last, v); }
            return sum;
        }

        public static string InWords(string text, string language)
        {
            Tongue say;
            if (!tongues.TryGetValue(language, out say)) return text;
            const string Not = @"(?<![\p{L}\d.,/:-])", NotNumber = @"(?<![\d.,])", End = @"(?![\p{L}\d])";
            string n = "(" + say.Number + ")";
            Func<Match, string> before = m => text.Substring(0, m.Index);
            text = Regex.Replace(text, @"[\u00A0\u202F\u2009\t]", " ").Replace('\u2212', '-').Replace('\u2011', '-').Replace("’", "'");

            foreach (var pair in say.Shorts) text = Regex.Replace(text, @"(?<![\p{L}.])" + Regex.Replace(pair.Key, @"^\p{Ll}", c => "[" + c.Value + c.Value.ToUpper() + "]") + (Regex.IsMatch(pair.Key, @"\p{L}$|\.\?$") ? @"(?!\p{L})" : ""),
                m => pair.Value + (m.Value.EndsWith(".") && m.Index + m.Length == text.Length && !pair.Value.EndsWith(".") ? "." : ""));
            text = Regex.Replace(text, @"(?<=[.!?])\.(?!\.)|(?<=et cetera\.),", "");  // after a short word that ends a sentence
            text = Regex.Replace(text, @"(?<=\p{L}{2})\.(?=\p{Ll}{2,4}(?!\p{L}))", " " + say.Point + " ");  // a site, a file

            // Dates
            text = Regex.Replace(text, Not + @"(\d{4})-(\d{2})-(\d{2})" + End, m => Date(m, 3, 2, 1, say, before(m)));
            text = Regex.Replace(text, Not + @"(\d{1,2})([/.-])(\d{1,2})\2(\d{4})" + End, m => say is English && int.Parse(m.Groups[3].Value) > 12 ? Date(m, 3, 1, 4, say, before(m)) : Date(m, 1, 3, 4, say, before(m)));
            if (!(say is English)) text = Regex.Replace(text, @"(?<=\b(?:le|du|au|op|am|vom|zum|el|del|al) )(\d{1,2})[/.](\d{2})\b(?!\.?\d|/|[:h]| ?(?:h|uur|Uhr|€|%))\.?(?= \p{Ll})?", m =>
            {
                int d = int.Parse(m.Groups[1].Value), o = int.Parse(m.Groups[2].Value);
                return d < 1 || d > 31 || o < 1 || o > 12 ? m.Value : say.Date(d, o, null, before(m)) + (m.Value.EndsWith(".") && !(say is German) ? "." : "");
            }, RegexOptions.IgnoreCase);
            var months = "(" + string.Join("|", say.Months) + ")";
            if (say is English)
            {
                text = Regex.Replace(text, Not + @"(\d{1,2})(?:st|nd|rd|th)?(?: of)? " + months + @"(?:,? (\d{4}))?" + End, m => Month(m, 1, 2, 3, say, ""));
                text = Regex.Replace(text, months + @" (\d{1,2})(?:st|nd|rd|th)?(?:,? (\d{4}))?" + End, m => Month(m, 2, 1, 3, say, ""));
            }
            else text = Regex.Replace(text, Not + @"(\d{1,2})(?:er|\.|º)? (?:de )?" + months + @"(?: (?:de(?:l)? )?(\d{4}))?" + End, m => Month(m, 1, 2, 3, say, before(m)), RegexOptions.IgnoreCase);

            // Times
            text = Regex.Replace(text, @"(?<=\d(?: ?(?:h|u|uur|Uhr|[ap]m)|h\d\d|:\d\d)) ?[-–—] ?(?=\d)", " " + say.To + " ");
            const string Hour = @"([01]?\d|2[0-4])";
            MatchEvaluator clock = m => say.Clock(int.Parse(m.Groups[1].Value), m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0, say is German);
            if (say is Dutch || say is German) text = Regex.Replace(text, Not + Hour + @"\.([0-5]\d) ?" + say.Hour + End, clock);
            text = Regex.Replace(text, Not + Hour + @":([0-5]\d)(?::[0-5]\d)?" + (say.Hour == null ? @"(?: ?(?=[ap]\.?m\b)|" + End + ")" : "(?: ?" + say.Hour + ")?" + End), m => clock(m) + (say.Hour == null ? " " : ""));
            if (say.Hour != null) text = Regex.Replace(text, Not + Hour + " ?" + say.Hour + "(?: ?([0-5]" + (say is German ? "?" : "") + @"\d))?(?: ?min)?" + End, clock);

            // Phone numbers, then versions and addresses
            text = Regex.Replace(text, @"(?<![\p{L}\d.,/:]|\d )(\+\d{1,3}|0\d{1,3})(?:[ ./-]?\(0\))?(?:[ ./]\d{2,4}){2,5}(?![\d%€])", m => (m.Value[0] == '+' ? say.Signs["+"] + " " : "") +
                string.Join(", ", Regex.Matches(m.Value, @"\d+").Cast<Match>().Select(d => d.Value.Length > 3 ? Spelled(d.Value, say) : (Spelled(d.Value.Substring(0, d.Value.Length - d.Value.TrimStart('0').Length), say) + " " + (d.Value.Trim('0').Length > 0 ? say.Alone(int.Parse(d.Value)) : "")).Trim())));
            text = Regex.Replace(text, @"(?<![\d.,])\d+(?:\.\d+)+(?![\d,]*\d)", m =>
                say is English && m.Value.Count(c => c == '.') == 1 || !(say is English) && Regex.IsMatch(m.Value, @"^[1-9]\d{0,2}(\.\d{3})+$") ? m.Value
                : string.Join(" " + say.Point + " ", m.Value.Split('.').Select(p => p.Length > 1 && p[0] == '0' || p.Length > 6 ? Spelled(p, say) : say.Alone(long.Parse(p)))));

            // From one to another, less than zero, and fractions
            text = Regex.Replace(text, @"(?<=\d) - (?=\d)", " " + say.Minus + " ");
            text = Regex.Replace(text, @"(?<=\d(?: ?(?:%|€|°C?))?) ?[-–—] ?(?=\d)", " " + say.To + " ");
            text = Regex.Replace(text, @"(?<![\p{L}\d)])[-–](?=\d)", say.Minus + " ");
            text = Regex.Replace(text, Not + @"([1-9]\d?)/([1-9]\d?)" + End + "(?!/)", m =>
            {
                int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
                return a == 1 && b >= 2 && b <= 4 ? say.Parts[b - 2] : a == 3 && b == 4 ? say.Whole(3, false) + " " + say.Parts[3] : say.Alone(a) + " " + say.Over + " " + say.Alone(b);
            });

            // Money, percents, degrees, units
            var moneys = "(" + Choice(say.Moneys.Keys) + ")";
            text = Regex.Replace(text, @"([€$£]) ?" + n + End, m => Price(m.Groups[2].Value, say.Moneys[m.Groups[1].Value], say));
            text = Regex.Replace(text, NotNumber + n + " ?" + moneys + @"(?!\p{L})", m => Price(m.Groups[1].Value, say.Moneys[m.Groups[2].Value], say));
            text = Regex.Replace(text, NotNumber + n + " ?%", m => Say(m.Groups[1].Value, say, false, !(say is German)) + " " + say.Percent);
            text = Regex.Replace(text, NotNumber + n + @" ?° ?(C|F)?(?!\p{L})", m => Say(m.Groups[1].Value, say, false, true) + " " + say.Degrees.Split('/')[One(m.Groups[1].Value) ? 0 : 1] + (m.Groups[2].Value == "F" ? " Fahrenheit" : ""));
            text = Regex.Replace(text, NotNumber + n + " ?(" + Choice(say.Units.Keys) + ")" + @"(?![\p{L}\d'²³])", m =>
            {
                var unit = say.Units[m.Groups[2].Value];
                return Say(m.Groups[1].Value, say, unit.Length > 2, true) + " " + unit[One(m.Groups[1].Value) && !(say is English && m.Groups[1].Value != "1") ? 0 : 1];
            });
            text = Regex.Replace(text, @"(?<=\p{L}) ?/ ?(?=(?:mois|an|jour|semaine|heure|personne|kg|month|year|day|week|hour|person|maand|jaar|dag|week|uur|persoon|Monat|Jahr|Tag|Woche|Stunde|Person|mes|año|día|semana|hora|persona)\b)", " " + say.Per + " ");

            // Ranks
            text = Regex.Replace(text, Not + @"(\d{1,4})(\.?[ºª]|(?:er|re|ère|es?|èmes?|eme|ième|st|nd|rd|th|ste|de))(?!\p{L})", m => say.Rank(long.Parse(m.Groups[1].Value), m.Groups[2].Value) ?? m.Value);
            if (say is French) text = Regex.Replace(text, @"\b([IVX]{1,6})(e|er|ème)(?= siècles?| arrondissement| République| dynastie)", m => say.Rank(Roman(m.Groups[1].Value), m.Groups[2].Value) ?? m.Value);
            if (say is French) text = Regex.Replace(text, @"(?<=\p{Ll} )Ier\b", "premier");
            if (say is German) text = Regex.Replace(text, Not + @"(\d{1,2})\. (?=Jahrhundert|Platz|Stock|Klasse|Mal\b|Kapitel|Etage|Tag\b|Woche|Runde)", m => ((German)say).Day(int.Parse(m.Groups[1].Value), before(m)) + " ");
            text = Regex.Replace(text, @"(?<=\p{Lu}?\p{Ll}{2,} )(?=[IVX]{2,}\b)(X{0,3}(?:IX|IV|V?I{0,3}))\b", m => m.Length == 0 ? "" : say.Alone(Roman(m.Value)));

            // Signs, then what is left of the numbers
            text = Regex.Replace(text, @"(?<=\d) ?[x*] ?(?=\d)", " " + say.Signs["×"] + " ");
            foreach (var unit in say.Units.Where(u => u.Key.IndexOfAny(new[] { '/', '²', '³' }) >= 0)) text = Regex.Replace(text, @"(?<![\p{L}\d])" + Regex.Escape(unit.Key) + @"(?!\p{L})", unit.Value[1]);
            text = Regex.Replace(text, @"(?<=[\p{L}\d]) ?/ ?(?=\d)", " " + say.Over + " ");
            text = Regex.Replace(text, @"(?<=[\p{L}\d)])\^(?=-?\d)", " " + say.Power + " ").Replace("²", " " + say.Squared).Replace("³", " " + say.Cubed);
            text = Regex.Replace(text, " ?= ?", say is French ? " égale " : say is English ? " equals " : say is Dutch ? " is " : say is German ? " gleich " : " es igual a ");
            foreach (var pair in say.Signs) text = text.Replace(pair.Key, " " + pair.Value + " ");
            text = Regex.Replace(text, @"(?<=\p{L})-?(?=\d)", " ");
            text = Regex.Replace(text, @"(?<=\d)-?(?=\p{L})", " ");
            text = Regex.Replace(text, NotNumber + n + @"(?= (\p{L}+))?", m => Say(m.Groups[1].Value, say, m.Groups[2].Success && say.Feminine(m.Groups[2].Value), m.Groups[2].Success && Counted(m, say)));
            text = Regex.Replace(text, @"\d+", m => Spelled(m.Value, say));
            text = text.Replace("%", " " + say.Percent).Replace("€", " euros ").Replace("$", " dollars ");
            text = Regex.Replace(text, @"[°*^|\\{}<>~_#=/]", " ");
            return Regex.Replace(Regex.Replace(text, @"\s+", " "), @" (?=[,.](?:\s|$))", "").Trim();
        }

        // Whether the word after a number is what it counts: "1 pomme", unlike "1 et 2". A year is not a count.
        static bool Counted(Match m, Tongue say)
        {
            var word = m.Groups[2].Value;
            if (m.Groups[1].Value.Length == 4 && !(say is French || say is Spanish)) return false;
            return say is German ? char.IsUpper(word[0]) : word.Length > 2;
        }

        static string Date(Match m, int day, int month, int year, Tongue say, string before)
        {
            int d = int.Parse(m.Groups[day].Value), o = int.Parse(m.Groups[month].Value);
            return d < 1 || d > 31 || o < 1 || o > 12 ? m.Value : say.Date(d, o, m.Groups[year].Value, before);
        }

        static string Month(Match m, int day, int month, int year, Tongue say, string before)
        {
            int d = int.Parse(m.Groups[day].Value);
            var name = m.Groups[month].Value;
            return d < 1 || d > 31 ? m.Value : say.Date(d, Array.FindIndex(say.Months, x => x.Equals(name, StringComparison.OrdinalIgnoreCase)) + 1, m.Groups[year].Success ? m.Groups[year].Value : null, before);
        }
    }
}
