using HighPerformanceGrid.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// .env bridge: HPG_SQL_CONNECTION -> ConnectionStrings:HighPerformanceGrid.
// Keeps credentials out of committed appsettings; the same variable feeds
// docker-compose for the SQL Server container. See .env.example.
var sqlConnection = Environment.GetEnvironmentVariable("HPG_SQL_CONNECTION");
if (!string.IsNullOrEmpty(sqlConnection))
{
    builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:HighPerformanceGrid"] = sqlConnection
    });
}

// Built-in DI, configuration and logging + OpenAPI (no Swashbuckle).
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Infrastructure: ISqlConnectionFactory + IRegistrationGridQueryService.
// Fails fast at startup when the connection string is missing.
builder.Services.AddHighPerformanceGridInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapControllers();

app.Run();

// Exposed for WebApplicationFactory<Program> in IntegrationTests.
public partial class Program { }
