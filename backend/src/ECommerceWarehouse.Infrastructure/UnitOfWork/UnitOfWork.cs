using System.Collections;
using ECommerceWarehouse.Application.Contracts.Persistence;
using ECommerceWarehouse.Application.Contracts.Services;
using ECommerceWarehouse.Infrastructure.Data;
using ECommerceWarehouse.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;

namespace ECommerceWarehouse.Infrastructure.UnitOfWork;

public class UnitOfWork : IUnitOfWork
{
    private readonly ApplicationDbContext _context;
    private readonly INotificationRealtimeBuffer? _notificationBuffer;
    private Hashtable? _repositories;

    public UnitOfWork(
        ApplicationDbContext context,
        INotificationRealtimeBuffer? notificationBuffer = null)
    {
        _context = context;
        _notificationBuffer = notificationBuffer;
    }

    public IGenericRepository<T> Repository<T>() where T : class
    {
        _repositories ??= new Hashtable();

        var type = typeof(T).Name;

        if (!_repositories.ContainsKey(type))
        {
            var repositoryType = typeof(GenericRepository<>);
            var repositoryInstance = Activator.CreateInstance(repositoryType.MakeGenericType(typeof(T)), _context);
            _repositories.Add(type, repositoryInstance);
        }

        return (IGenericRepository<T>)_repositories[type]!;
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var affected = await _context.SaveChangesAsync(cancellationToken);
        if (_context.Database.CurrentTransaction == null && _notificationBuffer != null)
        {
            await _notificationBuffer.FlushAsync(cancellationToken);
        }
        return affected;
    }

    public async Task ExecuteInTransactionAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        if (_context.Database.CurrentTransaction != null)
        {
            await operation(cancellationToken);
            return;
        }

        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async ct =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                await operation(ct);
                await transaction.CommitAsync(ct);
            }
            catch
            {
                _notificationBuffer?.Clear();
                await transaction.RollbackAsync(ct);
                _context.ChangeTracker.Clear();
                throw;
            }
        }, cancellationToken);

        if (_notificationBuffer != null)
        {
            await _notificationBuffer.FlushAsync(cancellationToken);
        }
    }

    public void Dispose() => _context.Dispose();
}
