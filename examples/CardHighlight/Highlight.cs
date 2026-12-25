using PisaDeck.Plugin;
namespace CardHighlight;

public class Highlight : IPlugin
{
    // Mark the last remaining copy of each card.
    public IEnumerable<Mark> OnChanged(IReadOnlyList<Row> rows) =>
        rows.Where(x => x.Area == Area.Deck && x.Count == 1 && x.Id.Length != 0)
            .Select(x => new Mark(x.Area, x.Id, "仅剩"));
}
