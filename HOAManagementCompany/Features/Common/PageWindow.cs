// <!-- REPOWISE:START domain=pagination -->
// 019-C FR-C2 / T095: one place that turns a list request's paging input into a safe window.
// `limit`/`offset` are the collection contract (constitution §4/§5); the older `page`/`pageSize`
// pair is a deprecated alias, mapped to the same window and clamped identically. Arithmetic is done
// in 64-bit and capped, so a huge `page` can never overflow into a negative Skip (a server error).
// <!-- REPOWISE:END -->

namespace HOAManagementCompany.Features.Common;

/// <summary>A clamped limit/offset window, with the equivalent legacy page number.</summary>
public readonly record struct PageWindow(int Limit, int Offset)
{
    /// <summary>Largest page size any collection endpoint returns.</summary>
    public const int MaxLimit = 100;

    /// <summary>Page size when the caller sends none (the long-standing default of these lists).</summary>
    public const int DefaultLimit = 50;

    /// <summary>The 1-based page this window starts on, for the deprecated `page` response field.</summary>
    public int Page => Offset / Limit + 1;

    /// <summary>
    /// Resolves the window. <paramref name="limit"/>/<paramref name="offset"/> win when either is
    /// sent; otherwise <paramref name="page"/>/<paramref name="pageSize"/> are mapped to them. Out of
    /// range values are clamped (limit to 1..<see cref="MaxLimit"/>, offset and page to at least
    /// their minimum), never rejected, so existing callers keep working and see the applied bound
    /// echoed back in the response.
    /// </summary>
    public static PageWindow Resolve(int? limit, int? offset, int? page, int? pageSize,
        int defaultLimit = DefaultLimit, int maxLimit = MaxLimit)
    {
        if (limit is not null || offset is not null)
            return new PageWindow(ClampLimit(limit, defaultLimit, maxLimit), Math.Max(0, offset ?? 0));

        var size = ClampLimit(pageSize, defaultLimit, maxLimit);
        var pageNumber = Math.Max(1, page ?? 1);
        var skip = Math.Min((long)(pageNumber - 1) * size, int.MaxValue);
        return new PageWindow(size, (int)skip);
    }

    private static int ClampLimit(int? value, int defaultLimit, int maxLimit) =>
        value is null ? defaultLimit : Math.Clamp(value.Value, 1, maxLimit);
}
