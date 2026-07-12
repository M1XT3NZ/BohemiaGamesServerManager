using MudBlazor;

namespace BohemiaServerManager.Web.Services;

public static class AppTheme
{
    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#2563eb",
            Secondary = "#0f766e",
            Tertiary = "#7c3aed",
            AppbarBackground = "#111827",
            AppbarText = "#f9fafb",
            Success = "#15803d",
            Warning = "#b45309",
            Error = "#b91c1c",
            Info = "#0369a1",
            Background = "#f8fafc",
            Surface = "#ffffff"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#60a5fa",
            Secondary = "#2dd4bf",
            Tertiary = "#a78bfa",
            AppbarBackground = "#0f172a",
            AppbarText = "#f8fafc",
            Success = "#22c55e",
            Warning = "#f59e0b",
            Error = "#f87171",
            Info = "#38bdf8",
            Background = "#111827",
            Surface = "#1f2937",
            DrawerBackground = "#111827"
        },
        LayoutProperties = new LayoutProperties
        {
            DrawerWidthLeft = "280px"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Inter", "Segoe UI", "Arial", "sans-serif"]
            },
            H1 = new H1Typography { FontSize = "2rem", FontWeight = "700" },
            H2 = new H2Typography { FontSize = "1.5rem", FontWeight = "700" },
            H3 = new H3Typography { FontSize = "1.25rem", FontWeight = "600" }
        }
    };
}
