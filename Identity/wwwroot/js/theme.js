const DARK_THEME = "dark";
const LIGHT_THEME = "light";
const DARK_THEME_QUERY = "(prefers-color-scheme: dark)";

document.documentElement.dataset.bsTheme =
    window.matchMedia(DARK_THEME_QUERY).matches ? DARK_THEME : LIGHT_THEME;
