using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace ECommerceWarehouse.Infrastructure.Repositories;

/// <summary>
/// Entity Framework Core implementation of the generic repository contract.
/// </summary>
/// <typeparam name="T">The entity type managed by this repository.</typeparam>
public class GenericRepository<T> : IGenericRepository<T> where T : class
{
    protected readonly ApplicationDbContext _context;

    /// <summary>
    /// Initializes a new instance of the <see cref="GenericRepository{T}"/> class.
    /// </summary>
    /// <param name="context">The database context utilized for persistence operations.</param>
    public GenericRepository(ApplicationDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Retrieves an entity by its primary key identifier using EF Core FindAsync.
    /// </summary>
    /// <param name="id">The unique identifier of the entity.</param>
    /// <returns>The matching entity instance, or null if not found.</returns>
    public async Task<T?> GetByIdAsync(long id) => await _context.Set<T>().FindAsync(id);

    /// <summary>
    /// Queries entities matching a predicate filter expression to avoid unbounded scans.
    /// </summary>
    /// <param name="predicate">A filter expression applied to the entity set.</param>
    /// <returns>A collection of matching entities materialized as a list.</returns>
    public async Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate) 
        => await _context.Set<T>().Where(predicate).ToListAsync();

    /// <summary>
    /// Asynchronously tracks a new entity for addition in the underlying DbSet.
    /// </summary>
    /// <param name="entity">The entity to add.</param>
    /// <returns>A task representing the asynchronous add operation.</returns>
    public async Task AddAsync(T entity) => await _context.Set<T>().AddAsync(entity);

    /// <summary>
    /// Marks an existing entity as modified in the underlying DbSet.
    /// </summary>
    /// <param name="entity">The entity to update.</param>
    public void Update(T entity) => _context.Set<T>().Update(entity);

    /// <summary>
    /// Marks an entity for deletion from the underlying DbSet.
    /// </summary>
    /// <param name="entity">The entity to remove.</param>
    public void Remove(T entity) => _context.Set<T>().Remove(entity);
}
