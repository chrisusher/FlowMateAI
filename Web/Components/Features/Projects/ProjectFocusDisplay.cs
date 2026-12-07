namespace Web.Components.Features.Projects;

internal static class ProjectFocusDisplay
{
    public static string Hours(int minutes) => (minutes / 60m).ToString("0.##");
}
