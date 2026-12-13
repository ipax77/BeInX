namespace beinx.shared.Interfaces;

public sealed record DraftSummary(string Key, string Table, int? EntityId, string? Name,
    DateTime UpdatedAt, bool Available);

public interface IDraftReader
{
    Task<List<DraftSummary>> GetAllDrafts();
    Task<HashSet<string>> Keys();
    Task RemoveAsync(params string[] keys);
}
