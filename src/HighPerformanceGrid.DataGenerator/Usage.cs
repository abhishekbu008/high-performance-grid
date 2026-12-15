namespace HighPerformanceGrid.DataGenerator;

internal static class Usage
{
    public static void Print()
    {
        Console.WriteLine("""
            HighPerformanceGrid DataGenerator - bulk-loads deterministic synthetic
            registration data into SQL Server via SqlBulkCopy.

            Per generated row n it writes: MainEntity, MainEntityRegistration,
            0-4 ChildRecord, 0-3 TransactionRecord and one consistent
            RegistrationGrid read-model row (aggregates match by construction).

            Usage:
              dotnet run --project src/HighPerformanceGrid.DataGenerator -- [options]

            Options:
              --profile <100k|1m|5m|10m>  Registration-count profile (default: 100k)
              --rows <N>                  Exact registration count (overrides --profile)
              --batch-size <N>            Rows per bulk-copy batch (default: 50000)
              --reset                     Delete previously generated rows first, then generate
              --clean                     Delete previously generated rows and exit (no generation)
              --connection "<value>"      Connection string override
              -h, --help                  Show this help

            Connection resolution (first strictly-parseable value wins):
              1. --connection
              2. HPG_SQL_CONNECTION / ConnectionStrings__HighPerformanceGrid env vars
              3. .env walked up from the output directory (never committed)

            Requirements:
              - database/apply-all.ps1 has been run (schema + seed 01 reference data).
              - SQL Server container hpg-sqlserver is running.
            """);
    }
}