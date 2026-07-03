using ConnectionDll;

namespace DataEngine.API.ExternalSource;

public class OracleService
{
    public string GetConnectionString()
    {
        var provider = new Class1();
        return provider.oracon.ConnectionString;
    }
}
