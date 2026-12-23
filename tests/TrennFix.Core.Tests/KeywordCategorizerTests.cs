using TrennFix.Core.Categorization;

namespace TrennFix.Core.Tests;

public class KeywordCategorizerTests
{
    [Theory]
    [InlineData("Spax Schraube 4x40 verzinkt", "Befestigungstechnik (Schrauben, Dübel, Nägel)")]
    [InlineData("Holzschraube Senkkopf 5x60", "Befestigungstechnik (Schrauben, Dübel, Nägel)")]
    [InlineData("Mantelleitung NYM-J 3x1,5 mm²", "Elektromaterial")]
    [InlineData("LED Panel 60x60", "Elektromaterial")]
    [InlineData("Rohrzange 2\"", "Werkzeug & Maschinen")]
    [InlineData("Glaswolle Klemmfilz 035", "Dämmstoffe")]
    [InlineData("Gipsplatte 12,5 mm", "Baustoffe (Zement, Mörtel, Beton, Steine, Gips)")]
    [InlineData("Zementmörtel 25 kg", "Baustoffe (Zement, Mörtel, Beton, Steine, Gips)")]
    [InlineData("Diesel", "Kraftstoff & Fahrzeug")]
    [InlineData("Versandkostenpauschale", "Transport & Versand")]
    [InlineData("Kopierpapier A4, 500 Blatt", "Büro & IT")]
    [InlineData("Schleifpapier K120", "Verbrauchsmaterial (Schleifmittel, Klebeband, Silikon)")]
    [InlineData("Silikon sanitär weiß 310 ml", "Verbrauchsmaterial (Schleifmittel, Klebeband, Silikon)")]
    [InlineData("Arbeitshandschuhe Nitril Gr. 10", "Arbeitsschutz & Arbeitskleidung")]
    [InlineData("Konstruktionsvollholz KVH 60x120", "Holz & Holzwerkstoffe")]
    [InlineData("Kupferrohr 15 mm", "Sanitär & Heizung")]
    [InlineData("Fliesenkleber flexibel", "Fliesen & Bodenbeläge")]
    [InlineData("Wasserwaage 80 cm", "Werkzeug & Maschinen")]
    [InlineData("Kaffeebohnen Crema 1 kg", "Lebensmittel & Bewirtung")]
    [InlineData("Business Flat L", null)]
    public void Recognises_material_by_keyword(string description, string? expected) =>
        Assert.Equal(expected, KeywordCategorizer.Match(description));

    [Fact]
    public void Every_keyword_category_exists_in_the_default_list() =>
        Assert.All(KeywordCategorizer.Keywords.Keys, k => Assert.Contains(k, Categories.Default));
}
