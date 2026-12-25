// Theme handling for TripFund Pro. Loaded in <head> (not deferred) so the right theme is applied before first paint.
// The choice is "light", "dark" or "auto" (follow the OS), stored in localStorage under "tf-theme".
(function () {
    const KEY = "tf-theme";
    const media = window.matchMedia("(prefers-color-scheme: dark)");

    function stored() {
        try {
            const v = localStorage.getItem(KEY);
            return v === "light" || v === "dark" ? v : "auto";
        } catch {
            return "auto";
        }
    }

    function resolve(choice) {
        return choice === "auto" ? (media.matches ? "dark" : "light") : choice;
    }

    function apply() {
        const choice = stored();
        const theme = resolve(choice);
        const root = document.documentElement;
        root.setAttribute("data-bs-theme", theme);
        root.setAttribute("data-tf-theme-choice", choice);
        const meta = document.querySelector('meta[name="theme-color"]');
        if (meta) meta.setAttribute("content", theme === "dark" ? "#0b1220" : "#1f4e8c");
        document.querySelectorAll("[data-tf-theme-label]").forEach(el => {
            el.textContent = choice === "auto" ? "Auto" : theme === "dark" ? "Dark" : "Light";
        });
        document.querySelectorAll("[data-tf-theme-icon]").forEach(el => {
            el.className = "bi " + (choice === "auto" ? "bi-circle-half" : theme === "dark" ? "bi-moon-stars" : "bi-sun");
        });
    }

    function set(choice) {
        try {
            if (choice === "auto") localStorage.removeItem(KEY);
            else localStorage.setItem(KEY, choice);
        } catch { /* private mode: the theme still applies for this page */ }
        apply();
    }

    // Light → Dark → Auto → Light …
    function cycle() {
        const next = { light: "dark", dark: "auto", auto: "light" }[stored()];
        set(next);
    }

    window.tfTheme = { apply, set, cycle, current: () => resolve(stored()), choice: stored };

    apply();
    media.addEventListener("change", () => { if (stored() === "auto") apply(); });

    // Clicks on [data-tf-theme-toggle] work in static and interactive render modes alike.
    document.addEventListener("click", e => {
        const btn = e.target.closest && e.target.closest("[data-tf-theme-toggle]");
        if (btn) { e.preventDefault(); cycle(); }
    });

    // Blazor enhanced navigation replaces the page content; re-sync the attributes and labels afterwards.
    document.addEventListener("DOMContentLoaded", apply);
    window.addEventListener("load", () => {
        if (window.Blazor && typeof window.Blazor.addEventListener === "function") {
            window.Blazor.addEventListener("enhancedload", apply);
        }
    });
})();
