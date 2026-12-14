namespace ERental.DTOs;

public sealed record PagedResult<T>(List<T> Items, int Total, int Page, int PageSize)
{
    public int PageCount => PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

public static class Paging
{
    public const int MaxPageSize = 200;

    public const int MaxUnpagedRows = 2000;

    public const int DefaultPageSize = 10;

    public static (int Page, int Size, int Skip, int Take) Normalize(int page, int pageSize)
    {
        if (pageSize <= 0) return (1, 0, 0, 0);
        var size = Math.Min(pageSize, MaxPageSize);
        var p = Math.Max(1, page);
        return (p, size, (p - 1) * size, size);
    }
}
