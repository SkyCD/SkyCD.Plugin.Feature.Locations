using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Properties;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.Feature.Locations;

internal sealed class TestCatalogService : ICatalogService
{
    internal const string DefaultCatalogId = "catalog-test";
    private readonly Dictionary<string, TestCatalogRepository> repositories = new(StringComparer.Ordinal);

    internal TestCatalogRepository Repository(string? catalogId = null)
    {
        var id = catalogId ?? DefaultCatalogId;
        if (!repositories.TryGetValue(id, out var repository))
        {
            repository = new TestCatalogRepository(id);
            repositories.Add(id, repository);
        }

        return repository;
    }

    public ICatalog GetCatalog(string? catalogId = null) => Repository(catalogId);

    public ICatalog CreateTemporaryCatalog()
    {
        var id = "temp-" + Guid.NewGuid().ToString("N");
        var repository = new TestCatalogRepository(id);
        repositories.Add(id, repository);
        return repository;
    }
}

internal sealed class TestCatalogRepository(string id) : ICatalog, ICatalogItems
{
    private readonly Dictionary<string, CatalogRecord> records = new(StringComparer.Ordinal);
    private readonly object gate = new();
    private PropertiesCollection properties = new();
    private IQueryable<CatalogRecord>? query;

    public string Id { get; } = id;

    public ICatalogItems Items => this;

    public PropertiesCollection Properties
    {
        get
        {
            lock (gate)
            {
                return new PropertiesCollection(properties);
            }
        }
    }

    internal CatalogRecord? GetRecord(string entryId)
    {
        lock (gate)
        {
            return records.GetValueOrDefault(entryId);
        }
    }

    internal void Seed(CatalogRecord record)
    {
        lock (gate)
        {
            records[record.Id] = record;
            query = null;
        }
    }

    internal void SetProperties(PropertiesCollection source)
    {
        lock (gate)
        {
            properties = new PropertiesCollection(source);
        }
    }

    internal int Count
    {
        get
        {
            lock (gate)
            {
                return records.Count;
            }
        }
    }

    private IQueryable<CatalogRecord> Queryable
    {
        get
        {
            lock (gate)
            {
                return query ??= CreateQuery();
            }
        }
    }

    public Type ElementType => typeof(CatalogRecord);
    public Expression Expression => Queryable.Expression;
    public IQueryProvider Provider => Queryable.Provider;
    public IEnumerator<CatalogRecord> GetEnumerator() => Queryable.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private IQueryable<CatalogRecord> CreateQuery()
    {
        var inner = records.Values.ToArray().AsQueryable();
        return new UpdatingQueryable<CatalogRecord>(new UpdatingQueryProvider(inner.Provider, this), inner.Expression);
    }

    public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task SavePropertiesAsync(PropertiesCollection saved,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saved);
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            properties = new PropertiesCollection(saved);
        }

        return Task.CompletedTask;
    }

    public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId,
        CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public void Dispose()
    {
    }

    private Task<int> ApplyUpdate(MethodCallExpression call, IQueryProvider inner)
    {
        var matching = inner.CreateQuery<CatalogRecord>(call.Arguments[0]).Cast<CatalogRecord>().ToList();
        if (call.Arguments[1] is not ConstantExpression { Value: IEnumerable assignments })
        {
            throw new NotSupportedException("Expected update assignments.");
        }

        var updates = new List<(string Key, object? Value)>();
        foreach (var assignment in assignments)
        {
            var type = assignment.GetType();
            var property = (LambdaExpression)type.GetField("Item1")!.GetValue(assignment)!;
            var value = type.GetField("Item2")!.GetValue(assignment);
            updates.Add((ReadPropertyKey(property), value));
        }

        lock (gate)
        {
            foreach (var record in matching)
            {
                if (!records.TryGetValue(record.Id, out var current))
                {
                    continue;
                }

                var properties = new PropertiesCollection(current.Properties);
                foreach (var (key, value) in updates)
                {
                    if (value is null)
                    {
                        properties.Remove(key);
                    }
                    else
                    {
                        properties[key] = value;
                    }
                }

                records[current.Id] = current with { Properties = properties };
            }

            query = null;
        }

        return Task.FromResult(matching.Count);
    }

    private static string ReadPropertyKey(LambdaExpression property)
    {
        var body = property.Body;
        while (body is UnaryExpression unary)
        {
            body = unary.Operand;
        }

        if (body is MethodCallExpression { Method.Name: "get_Item", Arguments.Count: 1 } call &&
            Expression.Lambda<Func<string>>(call.Arguments[0]).Compile()() is { } key)
        {
            return key;
        }

        throw new NotSupportedException("Expected a Properties indexer assignment.");
    }

    private sealed class UpdatingQueryProvider(IQueryProvider inner, TestCatalogRepository repository)
        : IQueryProvider
    {
        public IQueryable CreateQuery(Expression expression) =>
            throw new NotSupportedException();

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) =>
            new UpdatingQueryable<TElement>(this, expression);

        public object? Execute(Expression expression) => inner.Execute(expression);

        public TResult Execute<TResult>(Expression expression)
        {
            if (expression is MethodCallExpression call &&
                call.Method.Name == "ExecuteUpdateAsync" &&
                typeof(TResult) == typeof(Task<int>))
            {
                return (TResult)(object)repository.ApplyUpdate(call, inner);
            }

            return inner.Execute<TResult>(expression);
        }
    }

    private sealed class UpdatingQueryable<T>(IQueryProvider provider, Expression expression) : IOrderedQueryable<T>
    {
        public Type ElementType => typeof(T);

        public Expression Expression { get; } = expression;

        public IQueryProvider Provider { get; } = provider;

        public IEnumerator<T> GetEnumerator() =>
            Provider.Execute<IEnumerable<T>>(Expression).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

}
