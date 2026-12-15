using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// REZ-101: GET /rooms returns weekly_booking_count per room. The finance week runs from
// Monday 06:00 office-local time (inclusive) to the next Monday 06:00 (exclusive).
// Week of 2026-12-14: Warsaw 05:00Z..05:00Z, Lisbon 06:00Z..06:00Z.
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Seeding with an earlier clock keeps the generated demo bookings out of the tested weeks.
    private static readonly DateTimeOffset SeedTime = DateTimeOffset.Parse("2026-11-02T09:00:00Z");

    [Test]
    public async Task Counts_confirmed_bookings_starting_inside_each_office_week()
    {
        using var app = await StartWithDecemberBookings();
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-16T12:00:00Z"));
        using var client = Client(app);

        var counts = await Counts(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 2,
                    [2] = 1,
                    [3] = 0,
                    [4] = 0,
                    [5] = 0,
                    [7] = 2,
                    [8] = 0,
                    [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Monday_before_06_local_still_belongs_to_the_previous_week()
    {
        using var app = await StartWithDecemberBookings();
        // Monday 2026-12-21 05:30 in Warsaw, 04:30 in Lisbon.
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-21T04:30:00Z"));
        using var client = Client(app);

        var counts = await Counts(client, "/rooms");

        Assert.That(counts[1], Is.EqualTo(2));
        Assert.That(counts[2], Is.EqualTo(1));
        Assert.That(counts[7], Is.EqualTo(2));
    }

    [Test]
    public async Task Same_clock_gives_separate_week_bounds_for_Warsaw_and_Lisbon()
    {
        using var app = await StartWithDecemberBookings();
        // 06:00 in Warsaw (new week), 05:00 in Lisbon (still the previous week).
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-21T05:00:00Z"));
        using var client = Client(app);

        var counts = await Counts(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1,
                    [2] = 0,
                    [3] = 0,
                    [4] = 0,
                    [5] = 0,
                    [7] = 2,
                    [8] = 0,
                    [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Office_and_case_insensitive_equipment_filters_keep_counts()
    {
        using var app = await StartWithDecemberBookings();
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-16T12:00:00Z"));
        using var client = Client(app);

        Assert.That(
            await Counts(client, "/rooms?officeId=2"),
            Is.EqualTo(new Dictionary<int, int> { [7] = 2, [8] = 0, [9] = 0 })
        );
        Assert.That(
            await Counts(client, "/rooms?equipment=TABLICA"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 2, [2] = 1, [3] = 0, [8] = 0 })
        );
        Assert.That(
            await Counts(client, "/rooms?officeId=1&equipment=Wideokonferencja"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 2, [2] = 1, [4] = 0 })
        );
    }

    [Test]
    public async Task Only_rooms_list_exposes_the_weekly_count()
    {
        using var app = await StartWithDecemberBookings();
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-12-16T12:00:00Z"));
        using var client = Client(app);

        var offices = await client.GetStringAsync("/offices");
        var availability = await client.GetStringAsync("/rooms/1/availability?date=2026-12-16");

        Assert.That(offices, Does.Not.Contain("weekly_booking_count"));
        Assert.That(availability, Does.Not.Contain("weekly_booking_count"));
    }

    [Test]
    public async Task Week_after_DST_change_starts_at_06_local_time()
    {
        using var app = new ApiFactory();
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-02-01T09:00:00Z"));
        // EU summer time starts 2026-03-29. The week of 2026-03-30 starts at
        // 04:00Z in Warsaw (UTC+2) and 05:00Z in Lisbon (UTC+1).
        await Insert(app, 1, "2026-03-30T03:59:00Z", "confirmed"); // previous week
        await Insert(app, 1, "2026-03-30T04:00:00Z", "confirmed"); // start, counted
        await Insert(app, 1, "2026-04-06T04:00:00Z", "confirmed"); // end, excluded
        await Insert(app, 7, "2026-03-30T04:59:00Z", "confirmed"); // previous week
        await Insert(app, 7, "2026-03-30T05:00:00Z", "confirmed"); // start, counted
        await Insert(app, 7, "2026-04-06T05:00:00Z", "confirmed"); // end, excluded
        app.Clock.AdjustTime(DateTimeOffset.Parse("2026-04-01T12:00:00Z"));
        using var client = Client(app);

        var counts = await Counts(client, "/rooms");

        Assert.That(counts[1], Is.EqualTo(1));
        Assert.That(counts[7], Is.EqualTo(1));
    }

    private static async Task<ApiFactory> StartWithDecemberBookings()
    {
        var app = new ApiFactory();
        app.Clock.AdjustTime(SeedTime);

        // Warsaw: week 2026-12-14T05:00Z .. 2026-12-21T05:00Z.
        await Insert(app, 1, "2026-12-14T04:59:00Z", "confirmed"); // Monday 05:59 local, previous week
        await Insert(app, 1, "2026-12-14T05:00:00Z", "confirmed"); // Monday 06:00 local, counted
        await Insert(app, 1, "2026-12-16T09:00:00Z", "confirmed"); // counted
        await Insert(app, 1, "2026-12-21T05:00:00Z", "confirmed"); // next Monday 06:00, excluded
        await Insert(app, 2, "2026-12-13T22:00:00Z", "confirmed", "2026-12-14T07:00:00Z"); // overlaps only
        await Insert(app, 2, "2026-12-15T09:00:00Z", "cancelled");
        await Insert(app, 2, "2026-12-18T10:00:00Z", "confirmed"); // counted

        // Lisbon: week 2026-12-14T06:00Z .. 2026-12-21T06:00Z.
        await Insert(app, 7, "2026-12-14T05:00:00Z", "confirmed"); // Monday 05:00 local, previous week
        await Insert(app, 7, "2026-12-14T06:00:00Z", "confirmed"); // Monday 06:00 local, counted
        await Insert(app, 7, "2026-12-21T05:30:00Z", "confirmed"); // before Lisbon week end, counted
        await Insert(app, 7, "2026-12-21T06:00:00Z", "confirmed"); // next Monday 06:00, excluded
        await Insert(app, 8, "2026-12-16T10:00:00Z", "cancelled");

        // Inactive room stays hidden even with a booking in the week.
        await Insert(app, 6, "2026-12-16T10:00:00Z", "confirmed");
        return app;
    }

    private static async Task Insert(
        ApiFactory app,
        int roomId,
        string startsAtUtc,
        string status,
        string? endsAtUtc = null
    )
    {
        var start = DateTimeOffset.Parse(startsAtUtc).UtcDateTime;
        var end = endsAtUtc is null ? start.AddHours(1) : DateTimeOffset.Parse(endsAtUtc).UtcDateTime;
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,"
                + "created_at_utc,cancelled_at_utc) VALUES(@roomId,1,1,'REZ-101 test',1,@start,"
                + "@end,@status,1000,0,@created,@cancelled)",
            new
            {
                roomId,
                start,
                end,
                status,
                created = start.AddDays(-2),
                cancelled = status == "cancelled" ? start.AddHours(-1) : (DateTime?)null,
            }
        );
    }

    private static HttpClient Client(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return client;
    }

    private static async Task<Dictionary<int, int>> Counts(HttpClient client, string path)
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!.ToDictionary(
            room => room.GetProperty("id").GetInt32(),
            room => room.GetProperty("weekly_booking_count").GetInt32()
        );
    }
}
