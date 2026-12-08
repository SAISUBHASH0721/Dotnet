using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddScoped<ICaseloadRepository, CaseloadRepository>();

var app = builder.Build();
app.UseExceptionHandler();

app.MapGet("/api/v1/caseload", async (
    [FromQuery] string? programCode,
    [FromQuery] DateOnly? asOfDate,
    [FromQuery] int page,
    [FromQuery] int pageSize,
    ICaseloadRepository repo,
    CancellationToken ct) =>
{
    var (request, errors) = CaseloadRequest.Create(programCode, asOfDate, page, pageSize);
    if (request is null)
        return Results.ValidationProblem(errors);

    var (rows, total) = await repo.GetSummaryAsync(request, ct);

    return Results.Ok(new
    {
        items = rows,
        page = request.Page,
        pageSize = request.PageSize,
        totalCount = total
    });
});

app.Run();

public sealed record CaseloadRow(string CountyName, int OpenCases, int PendingReview);

public sealed record CaseloadRequest
{
    public const int MaxPageSize = 200;

    public string ProgramCode { get; private init; } = "";
    public DateOnly AsOfDate { get; private init; }
    public int Page { get; private init; }
    public int PageSize { get; private init; }

    private CaseloadRequest() { }

    public static (CaseloadRequest? Value, Dictionary<string, string[]> Errors) Create(
        string? programCode, DateOnly? asOfDate, int page, int pageSize)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(programCode))
            errors["programCode"] = ["programCode is required."];
        else if (programCode.Length > 10)
            errors["programCode"] = ["programCode cannot exceed 10 characters."];

        if (asOfDate is { } d && d > DateOnly.FromDateTime(DateTime.UtcNow))
            errors["asOfDate"] = ["asOfDate cannot be in the future."];

        if (pageSize is < 0 or > MaxPageSize)
            errors["pageSize"] = [$"pageSize must be between 1 and {MaxPageSize}."];

        if (errors.Count > 0) return (null, errors);

        return (new CaseloadRequest
        {
            ProgramCode = programCode!.Trim(),
            AsOfDate    = asOfDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
            Page        = page     <= 0 ? 1  : page,
            PageSize    = pageSize <= 0 ? 50 : pageSize
        }, errors);
    }
}

public interface ICaseloadRepository
{
    Task<(IReadOnlyList<CaseloadRow> Rows, int Total)> GetSummaryAsync(
        CaseloadRequest request, CancellationToken ct);
}

public sealed class CaseloadRepository(IConfiguration config) : ICaseloadRepository
{
    private readonly string _cs = config.GetConnectionString("Reporting")
        ?? throw new InvalidOperationException("Connection string 'Reporting' missing.");

    public async Task<(IReadOnlyList<CaseloadRow> Rows, int Total)> GetSummaryAsync(
        CaseloadRequest request, CancellationToken ct)
    {
        var p = new DynamicParameters();
        p.Add("@ProgramCode", request.ProgramCode, DbType.AnsiString, size: 10);
        p.Add("@AsOfDate", request.AsOfDate.ToDateTime(TimeOnly.MinValue), DbType.Date);
        p.Add("@Offset", (request.Page - 1) * request.PageSize, DbType.Int32);
        p.Add("@PageSize", request.PageSize, DbType.Int32);

        await using var cn = new SqlConnection(_cs);

        var cmd = new CommandDefinition(
            "rpt.usp_CaseloadSummary_Paged", p,
            commandType: CommandType.StoredProcedure,
            commandTimeout: 30,
            cancellationToken: ct);

        await using var reader = await cn.QueryMultipleAsync(cmd);

        var rows  = (await reader.ReadAsync<CaseloadRow>()).AsList();
        var total = await reader.ReadSingleAsync<int>();

        return (rows, total);
    }
}