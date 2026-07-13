using MudBlazor;

namespace BohemiaServerManager.Web.Services;

/// <summary>
/// Dark-only "server panel" theme (Pterodactyl/AMP inspired) with a violet accent.
/// Light mode is intentionally not offered; <see cref="MudTheme.PaletteLight"/> mirrors
/// the dark palette so the app looks identical regardless of any future toggle.
/// </summary>
public static class AppTheme
{
    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#8b5cf6",
            PrimaryDarken = "#7c3aed",
            PrimaryLighten = "#a78bfa",
            Secondary = "#22d3ee",
            Tertiary = "#f472b6",
            AppbarBackground = "#0f0e15",
            AppbarText = "#f5f3ff",
            Success = "#22c55e",
            Warning = "#f59e0b",
            Error = "#f43f5e",
            Info = "#818cf8",
            Background = "#0b0a10",
            BackgroundGray = "#0f0e14",
            Surface = "#16151d",
            DrawerBackground = "#121019",
            DrawerText = "#cbc6d9",
            DrawerIcon = "#9d97b3",
            LinesDefault = "#2a2733",
            TableLines = "#2a2733",
            Divider = "#2a2733",
            TextPrimary = "#f5f3ff",
            TextSecondary = "#a29cb8"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#8b5cf6",
            PrimaryDarken = "#7c3aed",
            PrimaryLighten = "#a78bfa",
            Secondary = "#22d3ee",
            Tertiary = "#f472b6",
            AppbarBackground = "#0f0e15",
            AppbarText = "#f5f3ff",
            Success = "#22c55e",
            Warning = "#f59e0b",
            Error = "#f43f5e",
            Info = "#818cf8",
            Background = "#0b0a10",
            BackgroundGray = "#0f0e14",
            Surface = "#16151d",
            DrawerBackground = "#121019",
            DrawerText = "#cbc6d9",
            DrawerIcon = "#9d97b3",
            LinesDefault = "#2a2733",
            TableLines = "#2a2733",
            Divider = "#2a2733",
            TextPrimary = "#f5f3ff",
            TextSecondary = "#a29cb8"
        },
        LayoutProperties = new LayoutProperties
        {
            DrawerWidthLeft = "280px",
            DefaultBorderRadius = "6px"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Inter", "Segoe UI", "Arial", "sans-serif"]
            },
            H1 = new H1Typography { FontSize = "2rem", FontWeight = "700" },
            H2 = new H2Typography { FontSize = "1.5rem", FontWeight = "700" },
            H3 = new H3Typography { FontSize = "1.25rem", FontWeight = "600" },
            H4 = new H4Typography { FontSize = "1.5rem", FontWeight = "700" },
            H5 = new H5Typography { FontSize = "1.125rem", FontWeight = "700" },
            H6 = new H6Typography { FontSize = "1rem", FontWeight = "700" },
            Subtitle2 = new Subtitle2Typography { FontWeight = "700" },
            Button = new ButtonTypography { TextTransform = "none", FontWeight = "600" }
        }
    };
}
