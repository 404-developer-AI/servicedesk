using System.Data;
using Dapper;

namespace Servicedesk.Infrastructure.Persistence;

/// Lets Dapper bind and read <see cref="DateOnly"/> for PostgreSQL `date`
/// columns. Dapper has no built-in DateOnly map, and the legacy resolver
/// (<see cref="LegacyDateAndTimeResolverFactory"/>) reads `date` as a
/// midnight DateTime — this handler converts both ways. Registered once by
/// <see cref="ServicedeskDataSource.Create"/>; existing models that read
/// DATE into DateTime are unaffected.
internal sealed class DapperDateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
{
    private static int _registered;

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            SqlMapper.AddTypeHandler(new DapperDateOnlyHandler());
    }

    public override void SetValue(IDbDataParameter parameter, DateOnly value)
    {
        parameter.DbType = DbType.Date;
        parameter.Value = value;
    }

    public override DateOnly Parse(object value) => value switch
    {
        DateOnly d => d,
        DateTime dt => DateOnly.FromDateTime(dt),
        _ => throw new DataException($"Cannot read {value.GetType().Name} as DateOnly."),
    };
}
