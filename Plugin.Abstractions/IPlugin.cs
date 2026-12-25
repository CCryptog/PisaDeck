namespace PisaDeck.Plugin;

public enum Area { Deck, Friendly, Opponent }
public sealed record Row(Area Area, string Id, string Name, int? Cost, int Count);
public sealed record Mark(Area Area, string Id, string Label);
public interface IPlugin
{
    void Initialize(string settingsDirectory) { }
    void OnStart() { }
    IEnumerable<Mark> OnChanged(IReadOnlyList<Row> rows);
    void OnEnd() { }
    void Shutdown() { }
}
