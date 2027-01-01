# Dashboard report access windows

The existing owner report and CSV URLs are unchanged:

- `GET /api/v1/dashboard/owner/reports`
- `GET /api/v1/dashboard/owner/reports/export`

Send the usual restaurant, report kind, period, filters and business-day hour.
The platform/manager permissions and the owner restaurant assignment are unchanged.
The server uses actual package activation and the earliest of contract end,
replacement or termination, not the scheduled activation date. Touching or
overlapping eligible intervals merge. Never-activated agreements grant no package access.
All presets use the same access check. `month` remains the rolling last 30 business
dates, while `quarter` and `year` retain their existing calendar boundaries.

If a request intersects multiple disconnected eligible intervals, both endpoints
return HTTP 400 and `code: "PackageReportPeriodsSeparated"` (5214). The additive
`reportAccess` field contains the original resolved business dates `from` and `to`,
`timeZone`, `dayStartHour` and sorted `windows`. Each window has UTC `startUtc`
(inclusive) and `endUtc` (exclusive). No report rows are returned in the error.

On selection, send both `windowStartUtc` and `windowEndUtc` on report and CSV
requests, using the exact UTC strings returned by the server. Do not round to
minutes, expand to a full day, or rebuild timestamps through millisecond-only date
objects. Pin the original dates and business-day hour: use `period=custom` for
relative day/week/month ranges and retain `quarter` or `year` with their original
calendar dates. Keep the same restaurant, report kind and other filters.

The server rejects partial/invalid window parameters (400), a window outside the
resolved calendar (400), any period with no eligible time (403), and an explicit
window that would have to be trimmed for missing access (403). If it spans several
eligible intervals, the server returns the separated-period response again:
`from` and `to` still describe the original calendar, while `windows` are clipped
to the selected UTC bounds. This also applies if a gap appears during the read.
Omitting the new parameters preserves the old behavior: one eligible interval
is applied automatically; a real gap is never silently bridged.

Report and CSV recheck the owner's package scope before returning data, even if
the read started without an active package history. If authorization or the
effective scope changes, rows read under the previous scope are not returned.

Package-restricted reports and explicit windows return `effectiveWindow` with the
applied UTC bounds. CSV uses the same validation, adds `period_start_utc`
and `period_end_utc_exclusive` for explicit window requests, and preserves
the existing columns for requests without window parameters. Preserve the
original request period and pin `effectiveWindow` when paging, drilling down or
exporting. The product never-sold view keeps its historical search, limited to
authorized historical sales for package-scoped owners. Historical table reports
do not append a live bill outside the applied window.

Annual responses that include monthly buckets still return 12 buckets. With an
effective window, bucket `coverage` is `full`, `partial` or `outside-window`,
using the same business-day hour and timezone. Outside-window buckets have null
quantity and amount; that is distinct from a real zero within an eligible bucket
or an incomplete financial amount. Partial buckets aggregate only the included
time. The month payload is unchanged when no effective window applies.
