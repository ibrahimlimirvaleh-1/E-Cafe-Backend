using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ECafe.Tests;

internal sealed class PublicReadProbe : DbCommandInterceptor, IMaterializationInterceptor
{
    internal List<string> Commands { get; } = [];
    internal Dictionary<string, int> Entities { get; } = [];
    internal Dictionary<string, int> UniqueEntities { get; } = [];
    private readonly HashSet<object> instances = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> keys = [];
    private readonly HashSet<Guid> commandIds = [];

    /// <summary>Sintetik bazada materializasiya olunan entity növlərini sayır; məzmun və credential toplamır.</summary>
    public object InitializedInstance(MaterializationInterceptionData data, object entity)
    {
        if (!instances.Add(entity)) return entity;
        var name = entity.GetType().Name;
        Entities[name] = Entities.GetValueOrDefault(name) + 1;
        var id = entity.GetType().GetProperty("Id")?.GetValue(entity);
        if (id != null && keys.Add(name + ":" + id))
            UniqueEntities[name] = UniqueEntities.GetValueOrDefault(name) + 1;
        return entity;
    }

    /// <summary>Yalnız sınaq SQL formasını və sorğu sayını ölçür; parametr dəyərləri saxlanılmır.</summary>
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (commandIds.Add(eventData.CommandId)) Commands.Add(command.CommandText);
        return ValueTask.FromResult(result);
    }
}
