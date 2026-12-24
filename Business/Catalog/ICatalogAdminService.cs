using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Business.Shared;

namespace Business.Catalog;

public interface ICatalogAdminService          // list: Admin, Developer; changes: Admin
{
    Task<IReadOnlyList<CatalogRow>> ListAsync(Actor a, CatalogKind kind, CancellationToken ct);
    Task<CatalogRow> SaveAsync(Actor a, CatalogKind kind, int? id, string name, CancellationToken ct);
    Task DeleteAsync(Actor a, CatalogKind kind, int id, CancellationToken ct);   // not_allowed when in use
}
