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
            Tertiary = "#9333ea",
            AppbarBackground = "#1f2937",
            AppbarText = "#f9fafb",
            Success = "#15803d",
            Warning = "#b45309",
            Error = "#b91c1c",
            Info = "#0369a1",
            Background = "#f8fafc",
            Surface = "#ffffff",
            DrawerBackground = "#ffffff",
            DrawerText = "#334155",
            DrawerIcon = "#475569",
            LinesDefault = "#e2e8f0",
            TableLines = "#e2e8f0",
            TextPrimary = "#111827",
            TextSecondary = "#64748b"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#7dd3fc",
            Secondary = "#34d399",
            Tertiary = "#c084fc",
            AppbarBackground = "#18181b",
            AppbarText = "#fafafa",
            Success = "#4ade80",
            Warning = "#fbbf24",
            Error = "#fb7185",
            Info = "#67e8f9",
            Background = "#111113",
            Surface = "#1c1c20",
            DrawerBackground = "#17171a",
            DrawerText = "#d4d4d8",
            DrawerIcon = "#a1a1aa",
            LinesDefault = "#2f3037",
            TableLines = "#2f3037",
            TextPrimary = "#f4f4f5",
            TextSecondary = "#a1a1aa"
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
            H3 = new H3Typography { FontSize = "1.25rem", FontWeight = "600" },
            H4 = new H4Typography { FontSize = "1.5rem", FontWeight = "700" },
            H5 = new H5Typography { FontSize = "1.125rem", FontWeight = "700" },
            H6 = new H6Typography { FontSize = "1rem", FontWeight = "700" },
            Subtitle2 = new Subtitle2Typography { FontWeight = "700" },
            Button = new ButtonTypography { TextTransform = "none", FontWeight = "600" }
        }
    };
}
