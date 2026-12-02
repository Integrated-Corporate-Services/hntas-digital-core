using HNTAS.Core.Api.Models;
using HNTAS.Core.Api.Models.Ofgem;

namespace HNTAS.Core.Api.Interfaces
{
    public interface ICsvImportService
    {
        Task<ImportResult> ImportFromCsvAsync(List<OfgemImportData> ofgemImportData, CancellationToken ct = default);
    }
}
