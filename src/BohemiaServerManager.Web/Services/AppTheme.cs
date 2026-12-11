using MudBlazor;

namespace BohemiaServerManager.Web.Services;

/// <summary>
/// "Field console" theme: dark graphite neutrals with an olive undertone and one signal-orange accent,
/// built for long sessions administering Arma and DayZ dedicated servers. Dark only; the light palette
/// mirrors the dark one so the app looks the same regardless of any future toggle.
/// Values are OKLCH-derived (neutrals hue 120, accent hue 55) and mirror the --bsm-* tokens in app.css.
/// Every text color below measures at least 4.5:1 on Surface; fills carry dark text (6.4:1 or better).
/// </summary>
public static class AppTheme
{
    private const string Ink = "#0e0f0b";

    public static readonly MudTheme Theme = new()
    {
        PaletteLight = CreatePalette<PaletteLight>(),
        PaletteDark = CreatePalette<PaletteDark>(),
        LayoutProperties = new LayoutProperties
        {
            DrawerWidthLeft = "248px",
            AppbarHeight = "56px",
            DefaultBorderRadius = "6px"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Inter", "Segoe UI", "system-ui", "sans-serif"],
                FontSize = "0.875rem",
                LineHeight = "1.5",
                LetterSpacing = "0"
            },
            H1 = Heading("2rem", new H1Typography()),
            H2 = Heading("1.75rem", new H2Typography()),
            H3 = Heading("1.5rem", new H3Typography()),
            H4 = Heading("1.625rem", new H4Typography()),
            H5 = Heading("1.25rem", new H5Typography()),
            H6 = Heading("1.0625rem", new H6Typography()),
            Subtitle1 = new Subtitle1Typography { FontSize = "0.9375rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "0" },
            Subtitle2 = new Subtitle2Typography { FontSize = "0.875rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "0" },
            Body1 = new Body1Typography { FontSize = "0.9375rem", LineHeight = "1.55", LetterSpacing = "0" },
            Body2 = new Body2Typography { FontSize = "0.875rem", LineHeight = "1.5", LetterSpacing = "0" },
            Caption = new CaptionTypography { FontSize = "0.8125rem", LineHeight = "1.4", LetterSpacing = "0" },
            Overline = new OverlineTypography { FontSize = "0.75rem", FontWeight = "600", LineHeight = "1.4", LetterSpacing = "0.06em" },
            Button = new ButtonTypography { FontSize = "0.875rem", FontWeight = "600", TextTransform = "none", LetterSpacing = "0", LineHeight = "1.5" }
        }
    };

    private static T Heading<T>(string size, T heading) where T : BaseTypography
    {
        heading.FontFamily = ["Barlow Semi Condensed", "Inter", "Segoe UI", "sans-serif"];
        heading.FontSize = size;
        heading.FontWeight = "600";
        heading.LineHeight = "1.2";
        heading.LetterSpacing = "-0.005em";
        return heading;
    }

    private static T CreatePalette<T>() where T : Palette, new() => new()
    {
        Black = Ink,
        White = "#eeefeb",
        Primary = "#f48d3c",
        PrimaryContrastText = Ink,
        PrimaryDarken = "#ca6719",
        PrimaryLighten = "#fda258",
        Secondary = "#aaaca4",
        SecondaryContrastText = Ink,
        Tertiary = "#6dbbe8",
        TertiaryContrastText = Ink,
        Info = "#6dbbe8",
        InfoContrastText = Ink,
        Success = "#61cb7c",
        SuccessContrastText = Ink,
        Warning = "#efca55",
        WarningContrastText = Ink,
        Error = "#f76560",
        ErrorContrastText = Ink,
        Dark = "#1e201a",
        DarkContrastText = "#eeefeb",
        Background = Ink,
        BackgroundGray = "#0a0b08",
        Surface = "#171813",
        AppbarBackground = "#0a0b08",
        AppbarText = "#eeefeb",
        DrawerBackground = "#0a0b08",
        DrawerText = "#aaaca4",
        DrawerIcon = "#85877f",
        TextPrimary = "#eeefeb",
        TextSecondary = "#aaaca4",
        TextDisabled = "#85877f",
        ActionDefault = "#aaaca4",
        ActionDisabled = "#5c5e56",
        ActionDisabledBackground = "#1e201a",
        LinesDefault = "#2c2d27",
        LinesInputs = "#686a62",
        TableLines = "#2c2d27",
        TableStriped = "#1e201a",
        TableHover = "#1e201a",
        Divider = "#2c2d27",
        DividerLight = "#1e201a",
        OverlayDark = "rgba(5, 6, 4, 0.72)",
        HoverOpacity = 0.06,
        GrayLight = "#41433c",
        GrayLighter = "#2c2d27",
        GrayDefault = "#85877f",
        GrayDark = "#41433c",
        GrayDarker = "#1e201a"
    };
}
