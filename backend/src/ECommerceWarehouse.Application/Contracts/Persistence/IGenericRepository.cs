using System.Linq.Expressions;

namespace ECommerceWarehouse.Application.Contracts.Persistence;

/// <summary>
/// Generic repository contract defining basic persistence operations for domain entities.
/// </summary>
/// <typeparam name="T">The entity type managed by this repository.</typeparam>
public interface IGenericRepository<T> where T : class
{
    /// <summary>
    /// Retrieves an entity by its primary key identifier.
    /// </summary>
    /// <param name="id">The unique identifier of the entity.</param>
    /// <returns>The matching entity instance, or null if no entity exists with the specified id.</returns>
    Task<T?> GetByIdAsync(long id);

    /// <summary>
    /// Queries entities matching the specified predicate filter expression.
    /// </summary>
    /// <param name="predicate">A filter expression applied to restrict the query.</param>
    /// <returns>A collection of entities satisfying the predicate.</returns>
    Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate);

    /// <summary>
    /// Adds a new entity to the persistence context.
    /// </summary>
    /// <param name="entity">The entity instance to persist.</param>
    /// <returns>A task representing the asynchronous add operation.</returns>
    Task AddAsync(T entity);

    /// <summary>
    /// Marks an entity as modified in the persistence context.
    /// </summary>
    /// <param name="entity">The modified entity instance.</param>
    void Update(T entity);

    /// <summary>
    /// Marks an entity for deletion from the persistence context.
    /// </summary>
    /// <param name="entity">The entity instance to remove.</param>
    void Remove(T entity);
}
