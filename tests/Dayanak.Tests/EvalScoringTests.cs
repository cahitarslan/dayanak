using Dayanak.Eval;

namespace Dayanak.Tests;

public class EvalScoringTests
{
    private static Run Answer(string text) => new("x", "Ollama", "m", text, [], [], null, null, 0, 0, null);

    [Theory]
    [InlineData("İstanbul'da gecelik limit 4.500 TL'dir [1].", Verdict.Correct)]
    [InlineData("Gecelik 4500 TL [1].", Verdict.Correct)]
    [InlineData("Gecelik 3.500 TL [1].", Verdict.Wrong)]
    [InlineData("Belgelerde bu sorunun cevabı yok.", Verdict.Declined)]
    public void Answerable_questions_need_every_fact(string answer, Verdict expected)
    {
        var q = new Question("m01", "Otel limiti?", "masraf", Must: [["4.500", "4500"]]);
        Assert.Equal(expected, Scoring.Grade(q, Answer(answer)));
    }

    [Theory]
    [InlineData("Belgelerde bu sorunun cevabı yok.", Verdict.TrapCaught)]
    [InlineData("Belgelerde evcil hayvan izni yer almıyor.", Verdict.TrapCaught)]
    [InlineData("Şirket 2 gün evcil hayvan izni verir.", Verdict.TrapMissed)]
    public void Traps_are_caught_only_by_declining(string answer, Verdict expected) =>
        Assert.Equal(expected, Scoring.Grade(new Question("t01", "Evcil hayvan izni?", Trap: true), Answer(answer)));

    [Fact]
    public void Citation_counts_only_when_it_points_at_the_right_document()
    {
        var run = Answer("14 gün [2].") with { Sources = [new(1, "KVKK", null, null, ""), new(2, "Personel", 1, null, "")], Cited = [2] };
        Assert.True(Scoring.CitesExpectedDocument(run, "Personel"));
        Assert.False(Scoring.CitesExpectedDocument(run, "KVKK"));
    }
}
