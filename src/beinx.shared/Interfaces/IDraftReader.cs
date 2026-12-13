namespace beinx.shared.Interfaces;

public interface IDraftReader
{
    Task<List<Draft<object>>> GetAllDrafts();
}
