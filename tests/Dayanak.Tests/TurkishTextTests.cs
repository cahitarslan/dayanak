using Dayanak.Search;

namespace Dayanak.Tests;

public class TurkishTextTests
{
    [Fact]
    public void Lower_cases_with_turkish_rules_before_stemming()
    {
        // Invariant lower-casing would turn "IŞIK" into "işik" and "İZİN" into "i̇zi̇n"; neither would match.
        Assert.Equal(["ışık", "izin"], TurkishText.Terms("IŞIK İZİN"));
    }

    [Fact]
    public void Inflected_forms_share_a_term()
    {
        var forms = new[] { "izinlerimi", "izinler", "izinlerden" }.Select(w => TurkishText.Terms(w).Single()).Distinct();
        Assert.Equal(["izinl"], forms);
    }

    [Fact]
    public void Drops_stop_words_and_keeps_numbers_whole()
    {
        Assert.Equal(["yıllı", "izin", "gün", "14"], TurkishText.Terms("Yıllık izin kaç gün, 14 gün mü?").Distinct());
    }

    [Fact]
    public void Or_query_contains_only_letters_digits_and_operators()
    {
        Assert.Equal("izin | 2026", TurkishText.OrQuery("izin & 2026 ! ' :*"));
        Assert.Null(TurkishText.OrQuery("ve ile mi?"));
    }
}
