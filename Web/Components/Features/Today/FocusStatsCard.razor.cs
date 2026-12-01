namespace Web.Components.Features.Today;

public partial class FocusStatsCard
{
    private string FocusDuration
    {
        get
        {
            var minutes = Stats.TodayMinutes;
            if (minutes < 60)
            {
                return $"{minutes}m";
            }

            var remainder = minutes % 60;
            return remainder == 0 ? $"{minutes / 60}h" : $"{minutes / 60}h {remainder}m";
        }
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        Observe(Stats);
    }


}
