using Muninn.Disc;

namespace Muninn.Disc.Tests;

public class DiscBudgetTests
{
    private static BudgetFilm[] Hours(double hours, int tracks = 1)
    {
        return new[] { new BudgetFilm(hours * 3600, tracks) };
    }

    [Fact]
    public void Budget_is_the_usable_capacity_minus_audio_menus_and_margin_over_the_playing_time()
    {
        var bd25 = DiscSizing.BluRayMedia[0];
        var films = Hours(1);
        var expectedBytes = (bd25.UsableBytes * 0.97) - DiscBudget.MenuReserveBytes(DiscFormat.Bd) - (3600 * 384 * 1000.0 / 8.0);
        var expectedKbps = expectedBytes * 8.0 / 1000.0 / 3600;
        Assert.Equal(expectedKbps, DiscBudget.BudgetKbps(DiscFormat.Bd, bd25, films), 3);
    }

    [Fact]
    public void Films_played_twice_by_play_all_count_twice_on_menu_discs_only()
    {
        var films = new[] { new BudgetFilm(1800), new BudgetFilm(1800) };
        var bd = DiscBudget.BudgetKbps(DiscFormat.Bd, DiscSizing.BluRayMedia[1], films);
        var single = DiscBudget.BudgetKbps(DiscFormat.Bd, DiscSizing.BluRayMedia[1], new[] { new BudgetFilm(3600) });
        Assert.True(bd < single * 0.8, $"{bd} vs {single}");
        var dvd = DiscBudget.BudgetKbps(DiscFormat.Dvd, DiscSizing.DvdMedia[0], films);
        var dvdSingle = DiscBudget.BudgetKbps(DiscFormat.Dvd, DiscSizing.DvdMedia[0], new[] { new BudgetFilm(3600) });
        Assert.Equal(dvdSingle, dvd, 3);
    }

    [Fact]
    public void A_short_film_keeps_the_normal_quality_on_the_smallest_disc()
    {
        var plan = DiscBudget.Plan(DiscFormat.Bd, Hours(1));
        Assert.Equal("bd25", plan.Media.Key);
        Assert.False(plan.Reduced);
        Assert.True(plan.Fits);
        Assert.Null(plan.Warning);
        Assert.Equal(15000, plan.VideoKbps);
        Assert.Equal(25000, plan.CapKbps);
    }

    [Fact]
    public void The_estimate_is_the_cap_and_never_above_the_medium()
    {
        // 3.5 hours of Blu-ray on a BD-25: 15 Mbit/s no longer fits, the cap bites.
        var plan = DiscBudget.Plan(DiscFormat.Bd, Hours(3.5), "bd25");
        Assert.True(plan.Reduced);
        Assert.True(plan.Fits);
        Assert.True(plan.CapKbps < 15000);
        Assert.True(plan.VideoKbps <= plan.CapKbps);
        Assert.True(plan.Bytes <= plan.Media.UsableBytes, $"{plan.Bytes} > {plan.Media.UsableBytes}");
        Assert.Contains("Para que quepa en un BD-25 de 23 GB se baja un poco la calidad (media", plan.Warning);
    }

    [Fact]
    public void Uhd_is_capped_at_the_spec_peak_and_the_bound_follows_the_cap()
    {
        var plan = DiscBudget.Plan(DiscFormat.Uhd, Hours(0.25));
        Assert.Equal(60000, plan.CapKbps);
        Assert.Equal(60000, plan.VideoKbps);
        var long_ = DiscBudget.Plan(DiscFormat.Uhd, Hours(2), "bd50");
        Assert.InRange(long_.CapKbps, 30000, 59999);
        Assert.Equal(long_.CapKbps, long_.VideoKbps);
        Assert.True(long_.Bytes <= long_.Media.UsableBytes);
    }

    [Fact]
    public void A_strong_reduction_suggests_the_next_bigger_disc()
    {
        var plan = DiscBudget.Plan(DiscFormat.Uhd, Hours(5.5), "bd50");
        Assert.True(plan.BudgetKbps < 18000, plan.BudgetKbps.ToString());
        Assert.True(plan.Fits);
        Assert.Equal("bd66", plan.Suggestion?.Key);
        Assert.Contains("BD-66", plan.Warning);

        var bd = DiscBudget.Plan(DiscFormat.Bd, Hours(5), "bd25");
        Assert.True(bd.BudgetKbps < 10000);
        Assert.Equal("bd50", bd.Suggestion?.Key);
        Assert.Contains("BD-50", bd.Warning);
    }

    [Fact]
    public void A_mild_reduction_does_not_suggest_anything()
    {
        var plan = DiscBudget.Plan(DiscFormat.Bd, Hours(3.5), "bd25");
        Assert.True(plan.Reduced);
        Assert.InRange(plan.BudgetKbps, 10000, 15000);
        Assert.Null(plan.Suggestion);
    }

    [Fact]
    public void Below_the_floor_it_does_not_fit_and_the_biggest_disc_is_used_without_a_choice()
    {
        var plan = DiscBudget.Plan(DiscFormat.Bd, Hours(30));
        Assert.Equal("bd50", plan.Media.Key);
        Assert.False(plan.Fits);
        Assert.Contains("calidad quedaría demasiado baja", plan.Warning);
    }

    [Fact]
    public void Dvd_and_avchd_are_capped_too()
    {
        var dvd = DiscBudget.Plan(DiscFormat.Dvd, Hours(2), "dvd5");
        Assert.True(dvd.Reduced);
        Assert.True(dvd.CapKbps < DvdEncoding.VideoKbps);
        Assert.True(dvd.Bytes <= dvd.Media.UsableBytes);
        var avchd = DiscBudget.Plan(DiscFormat.Avchd, Hours(1), "dvd5");
        Assert.True(avchd.CapKbps < AvchdBuilder.MaxRateKbps);
        Assert.True(avchd.Bytes <= avchd.Media.UsableBytes);
    }

    [Fact]
    public void The_check_after_encoding_fails_with_a_clear_spanish_error_when_the_streams_do_not_fit()
    {
        var media = DiscSizing.BluRayMedia[0];
        DiscBudget.EnsureFits(DiscFormat.Bd, new List<long> { 10_000_000_000 }, media);
        var ex = Assert.Throws<DiscDoesNotFitException>(() => DiscBudget.EnsureFits(DiscFormat.Bd, new List<long> { 23_000_000_000 }, media));
        Assert.Contains("BD-25", ex.PersonMessage);
        Assert.Contains("Elige un disco más grande", ex.PersonMessage);
        Assert.Contains("23,", ex.PersonMessage);
    }

    [Fact]
    public void The_encoder_arguments_carry_the_cap()
    {
        var format = BluRayEncoding.ChooseFormat(new Muninn.Core.Model.Fps(25, 1));
        var args = BluRayEncoding.VideoArgs("in.mp4", "out.264", format, "medium", 9000, 30000, 9000);
        Assert.Contains("9000k", args);
        Assert.Contains("vbv-maxrate=9000", string.Join(' ', args));
        var uhd = UhdEncoding.X265Params(UhdEncoding.ChooseFormat(new Muninn.Core.Model.Fps(25, 1)), 35000);
        Assert.Contains("vbv-maxrate=35000:vbv-bufsize=35000", uhd);
    }
}
