using RAGAdminPanel.Data.Entities;

namespace RAGAdminPanel.Services;

public interface IEvaluationService
{
    Task<EvaluationRunEntity> MeasureAsync(
        EvaluationInput input, string profile, Guid? botId, RAGOptions? ragOptions,
        IProgress<(int Completed, int Total)>? progress, CancellationToken ct);

    Task<EvaluationRunEntity> StartEvaluationAsync(int datasetSize = 200, string profile = "default", Guid? botId = null, RAGOptions? ragOptions = null, CancellationToken cancellationToken = default);
    Task<EvaluationRunEntity?> GetEvaluationAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<EvaluationRunEntity>> GetRecentEvaluationsAsync(int take = 20, CancellationToken cancellationToken = default);
}


