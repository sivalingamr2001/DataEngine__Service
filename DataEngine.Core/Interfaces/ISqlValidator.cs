using DataEngine.Core.Domain;

namespace DataEngine.Core.Interfaces;

public interface ISqlValidator
{
    void ValidateReadOnlyQuery(string sql);
    void ValidateDirectQuery(string sql, DatabaseConfig config);
}