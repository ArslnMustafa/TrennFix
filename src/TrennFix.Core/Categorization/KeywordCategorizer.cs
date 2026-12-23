using TrennFix.Core.Storage;

namespace TrennFix.Core.Categorization;

/// <summary>
/// Free, offline categorisation with keywords. German compound words are handled by substring matching
/// ("Holzschraube" contains "schraube"); the longest matching keyword wins, so "Rohrzange" is a tool and not a pipe,
/// and "Glaswolle" is insulation and not glass. Products it cannot place stay uncategorised.
/// </summary>
public sealed class KeywordCategorizer : ICategorizer
{
    public string Source => CategorySources.Rule;

    /// <summary>Keywords per default category (lower case, umlauts written as ae/oe/ue/ss).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Keywords = new Dictionary<string, string[]>
    {
        ["Holz & Holzwerkstoffe"] =
        [
            "holz", "brett", "bohle", "latten", "dachlatte", "konterlatte", "holzlatte", "kantholz", "balken", "leiste", "osb", "spanplatte", "mdf", "sperrholz",
            "multiplex", "schalung", "schaltafel", "kvh", "bsh", "rahmenholz", "rauspund", "hobeldiele", "furnier", "holzplatte",
        ],
        ["Metall & Stahl"] =
        [
            "stahl", "metall", "eisen", "blech", "flachstahl", "rundstahl", "baustahl", "bewehrung", "baustahlmatte", "alu", "aluminium",
            "edelstahl", "vierkantrohr", "stahlrohr", "trapezblech", "zinkblech", "winkelprofil", "u-profil", "t-profil", "draht",
            "bindedraht", "stahltraeger",
        ],
        ["Befestigungstechnik (Schrauben, Dübel, Nägel)"] =
        [
            "schraube", "schrauben", "spax", "duebel", "nagel", "naegel", "sechskantmutter", "mutter m", "unterlegscheibe", "anker",
            "gewindestange", "niete", "nieten", "klammer", "klammern", "bolzen", "winkelverbinder", "lochband", "lochblech",
            "balkenschuh", "stuetzenfuss", "senkkopf", "tellerkopf", "befestigung", "schwerlastanker", "rahmenduebel",
        ],
        ["Elektromaterial"] =
        [
            "kabel", "leitung", "nym", "steckdose", "schalter", "sicherung", "leitungsschutz", "fi-schalter", "abzweigdose",
            "lampe", "leuchte", "led", "schutzleiter", "klemme", "wago", "verteiler", "leerrohr", "kabelkanal", "stecker", "lichtschalter",
            "schukostecker", "verlaengerung", "kabeltrommel", "installationsrohr", "gluehbirne", "trafo",
        ],
        ["Sanitär & Heizung"] =
        [
            "kupferrohr", "pressfitting", "fitting", "muffe", "ventil", "eckventil", "armatur", "wc", "waschbecken", "waschtisch",
            "siphon", "heizung", "heizkoerper", "thermostat", "abfluss", "ht-rohr", "kg-rohr", "verbundrohr", "mischbatterie",
            "spuelkasten", "flexschlauch", "duschwanne", "duscharmatur", "boiler", "rohrschelle", "abwasser",
        ],
        ["Baustoffe (Zement, Mörtel, Beton, Steine, Gips)"] =
        [
            "zement", "moertel", "beton", "estrich", "gips", "putz", "kalk", "sand", "kies", "splitt", "stein", "ziegel",
            "kalksandstein", "porenbeton", "ytong", "gipskarton", "gipsplatte", "gipskartonplatte", "rigips", "spachtelmasse", "fertigbeton", "schotter",
            "mauerstein", "pflaster", "randstein", "betonstein", "trockenbau", "fertigputz", "haftgrund",
        ],
        ["Dämmstoffe"] =
        [
            "daemm", "daemmung", "mineralwolle", "glaswolle", "steinwolle", "styropor", "eps", "xps", "pur", "isolierung",
            "trittschall", "daemmplatte", "klemmfilz", "rohrisolierung",
        ],
        ["Farben, Lacke & Klebstoffe"] =
        [
            "farbe", "lack", "grundierung", "tiefgrund", "dispersion", "wandfarbe", "lasur", "kleber", "klebstoff", "leim",
            "montagekleber", "holzschutz", "abtoenfarbe", "spruehdose", "buntlack", "voranstrich",
        ],
        ["Fliesen & Bodenbeläge"] =
        [
            "fliese", "fliesen", "fliesenkleber", "fugenmasse", "fugenmoertel", "laminat", "parkett", "vinyl", "teppich",
            "sockelleiste", "bodenbelag", "pvc-boden", "feinsteinzeug", "dielenboden", "trittschalldaemmung",
        ],
        ["Kunststoff, Folien & Abdichtung"] =
        [
            "folie", "abdeckfolie", "dampfbremse", "dampfsperre", "plane", "abdichtung", "bitumen", "dachpappe", "dichtband",
            "kunststoff", "pe-folie", "pu-schaum", "bauschaum", "montageschaum", "dichtschlaemme", "noppenbahn", "flies",
        ],
        ["Glas"] = ["glas", "glasscheibe", "spiegel", "isolierglas", "verglasung", "acrylglas", "plexiglas"],
        ["Werkzeug & Maschinen"] =
        [
            "bohrer", "bit", "bits", "saege", "saegeblatt", "hammer", "zange", "rohrzange", "schraubendreher", "schraubenzieher",
            "akkuschrauber", "bohrmaschine", "schleifer", "winkelschleifer", "flex", "trennscheibe", "meissel", "kelle",
            "wasserwaage", "zollstock", "massband", "leiter", "cutter", "messer", "werkzeug", "maschine", "akku", "ladegeraet",
            "stemmeisen", "spachtel", "pinsel", "farbroller", "quast", "schubkarre", "eimer", "kartuschenpistole", "bohrhammer",
            "stichsaege", "kreissaege", "kappsaege", "schluessel", "steckschluessel", "bitset", "lochsaege", "fliesenschneider",
        ],
        ["Verbrauchsmaterial (Schleifmittel, Klebeband, Silikon)"] =
        [
            "schleifpapier", "sandpapier", "schleifmittel", "schleifscheibe", "schleifband", "klebeband", "kreppband", "panzerband", "silikon",
            "acryl", "kartusche", "muellsack", "abdeckvlies", "malerkrepp", "kabelbinder", "abdeckpapier", "schleifvlies",
        ],
        ["Arbeitsschutz & Arbeitskleidung"] =
        [
            "handschuh", "handschuhe", "schutzbrille", "gehoerschutz", "helm", "schutzhelm", "warnweste", "sicherheitsschuh",
            "arbeitsschuh", "arbeitshose", "arbeitsjacke", "atemschutz", "maske", "ffp2", "ffp3", "overall", "knieschoner",
            "arbeitskleidung", "sicherheitsstiefel", "regenjacke", "erste hilfe", "verbandkasten",
        ],
        ["Kraftstoff & Fahrzeug"] =
        [
            "diesel", "benzin", "super e10", "super e5", "adblue", "kraftstoff", "tanken", "motoroel", "reifen", "kfz",
            "inspektion", "waschanlage", "autowaesche", "maut", "parkgebuehr", "werkstatt", "scheibenwischer", "fahrzeug",
            "tankstelle", "ladestrom",
        ],
        ["Büro & IT"] =
        [
            "papier", "kopierpapier", "toner", "druckerpatrone", "patrone", "ordner", "kugelschreiber", "briefumschlag",
            "briefmarke", "laptop", "computer", "monitor", "maus", "tastatur", "software", "lizenz", "drucker", "usb",
            "telefon", "handy", "mobilfunk", "internet", "festnetz", "datev", "buero", "notizblock", "stifte", "flatrate",
        ],
        ["Reinigung & Hygiene"] =
        [
            "reiniger", "reinigung", "putzmittel", "seife", "toilettenpapier", "papierhandtuch", "desinfektion", "muellbeutel",
            "besen", "wischmop", "spuelmittel", "handwaschpaste", "putztuch", "hygiene",
        ],
        ["Miete, Entsorgung & Dienstleistung"] =
        [
            "miete", "mietgeraet", "container", "entsorgung", "abfall", "bauschutt", "dienstleistung", "montage", "wartung",
            "reparatur", "arbeitslohn", "stundenlohn", "service", "gebuehr", "beratung", "pruefung", "leihgebuehr",
        ],
        ["Transport & Versand"] =
        [
            "versand", "fracht", "lieferung", "spedition", "transport", "versandkosten", "lieferkosten", "zustellung",
            "anlieferung", "kranentladung", "porto",
        ],
        ["Lebensmittel & Bewirtung"] =
        [
            "kaffee", "mineralwasser", "getraenk", "getraenke", "essen", "brot", "broetchen", "milch", "zucker", "bewirtung",
            "restaurant", "snack", "pizza", "doener", "imbiss", "verpflegung",
        ],
    };

    public Task<Dictionary<int, string>> CategorizeAsync(IReadOnlyList<CategorizeItem> items, IReadOnlyList<string> categories,
        IReadOnlyList<(string Description, string Category)> examples, CancellationToken ct)
    {
        var result = new Dictionary<int, string>();
        var allowed = categories.ToHashSet();
        foreach (var item in items)
            if (Match(item.Description) is { } c && allowed.Contains(c))
                result[item.Id] = c;
        return Task.FromResult(result);
    }

    /// <summary>Best category for a description, or null.</summary>
    public static string? Match(string description)
    {
        var text = Normalize(description);
        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string? best = null;
        var bestScore = 0;
        foreach (var (category, words) in Keywords)
        {
            foreach (var w in words)
            {
                int score;
                if (w.Contains(' ')) score = (" " + text + " ").Contains(" " + w + " ") ? w.Length + 2 : 0;
                else if (w.Length <= 3)
                    // short keywords (led, eps, wc, kfz …) only as a whole word or with a number/hyphen after them
                    score = tokens.Any(t => t == w || t.StartsWith(w + "-") || t.Length > w.Length && t.StartsWith(w) && char.IsDigit(t[w.Length]))
                        ? w.Length + 2 : 0;
                else score = tokens.Any(t => t == w) ? w.Length + 2 : tokens.Any(t => t.Contains(w)) ? w.Length : 0;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = category;
                }
            }
        }
        return best;
    }

    private static string Normalize(string s)
    {
        s = s.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        var chars = s.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : ' ').ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
