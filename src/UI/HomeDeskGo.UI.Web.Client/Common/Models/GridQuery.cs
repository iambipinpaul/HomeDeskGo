namespace HomeDeskGo.UI.Web.Client.Common.Models;

internal sealed class GridQuery<T>(
    ApiCallService api,
    Func<GetRequestInput, CancellationToken, Task<Response<PaginationResponse<T>>>> getPage) : IDisposable
{
    private GetRequestInput request = new();
    private long generation;
    private bool disposed;

    public int PageSize => request.MaxResultCount;
    public PaginationResponse<T> Page { get; private set; } = new();
    public bool IsLoading { get; private set; } = true;

    public Task LoadAsync(LoadDataArgs args)
    {
        if (disposed) return Task.CompletedTask;
        // Never mutate a request that an earlier call may still be serializing.
        request = new GetRequestInput(maxResultCount: args.Top ?? 10, skipCount: args.Skip ?? 0,
            orderBy: args.OrderBy, filter: args.Filter);
        return ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        if (disposed) return;

        long current = ++generation;
        GetRequestInput snapshot = request;
        IsLoading = true;
        Response<PaginationResponse<T>> response = await api.CallAsync(() => getPage(snapshot, CancellationToken.None));
        if (disposed || current != generation) return;

        Page = response.Data ?? new();
        IsLoading = false;
    }

    public void Dispose() => disposed = true;
}
