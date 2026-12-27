namespace Bemo
open System
open System.Windows.Forms
open Microsoft.Win32

module ThemeService =
    let private changedEvent = Event<unit>()
    let changed = changedEvent.Publish
    let notifyChanged() = changedEvent.Trigger()

    let private darkPreference name =
        try
            use key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
            if isNull key then false
            else
                match key.GetValue(name) with
                | :? int as value -> value = 0
                | _ -> false
        with _ -> false
    let systemIsDark() = darkPreference "AppsUseLightTheme"

    /// The logo's dark outline keeps its light front tab clear on light and dark taskbars alike.
    let appIconName = "Bemo.ico"

    let systemAccentShades() = SystemAccent.read()

    // Read the registry on system notifications, never from a control's paint callback.
    let mutable private systemDark = if systemIsDark() then 1 else 0
    let mutable private taskbarDark = if darkPreference "SystemUsesLightTheme" then 1 else 0
    let taskbarIsDark() = System.Threading.Volatile.Read(&taskbarDark)=1
    let private cachedSystemDark() = System.Threading.Volatile.Read(&systemDark)=1
    let private refreshSystemTheme() =
        System.Threading.Volatile.Write(&systemDark,if systemIsDark() then 1 else 0)
        System.Threading.Volatile.Write(&taskbarDark,if darkPreference "SystemUsesLightTheme" then 1 else 0)
        SystemAccent.refresh()
    let accent dark = SystemAccent.fill dark
    let accentText dark = SystemAccent.text dark

    // Tab groups run on their own UI threads and read the appearance while handling a
    // theme change. Reading it through Services.settings waits on the main thread, which
    // may itself be waiting to deliver that same change to them. Settings publishes every
    // change here from its own thread; other threads read that copy without waiting.
    let mutable private published : (int * AppearancePreferences) option = None
    let publishPreferences (value:AppearancePreferences) =
        System.Threading.Volatile.Write(&published,Some(System.Threading.Thread.CurrentThread.ManagedThreadId,value))
    let private currentPreferences() =
        match System.Threading.Volatile.Read(&published) with
        | Some(owner,value) when owner<>System.Threading.Thread.CurrentThread.ManagedThreadId -> value
        | _ -> Services.settings.appearance

    let isDarkFor (preferences:AppearancePreferences) =
        Theme.usesDark preferences.mode (cachedSystemDark())
    let currentIsDark() = isDarkFor (currentPreferences())

    let mutable private wallpaper : GlassWallpaperCache option = None
    let wallpaperUnavailable() =
        System.Threading.Volatile.Read(&wallpaper) |> Option.exists(fun cache -> cache.Unavailable)
    let withWallpaper (appearance:TabAppearanceInfo) =
        let effects = appearance.tabEffects
        match effects.fill with
        | GlassFill _ ->
            match System.Threading.Volatile.Read(&wallpaper) |> Option.bind(fun cache -> cache.Get()) with
            | Some picture ->
                let layer = {wallpaper=picture;origin=picture.PreviewCenter}
                {appearance with tabEffects={effects with glassLayer=Some layer}}
            | None -> {appearance with tabEffects={effects with fill=SolidFill; glassLayer=None}}
        | _ -> appearance

    let currentAppearance() =
        let settings = currentPreferences()
        let dark = isDarkFor settings
        let palette,effects = ThemePresets.profile dark settings
        Theme.resolveWith dark SystemInformation.HighContrast settings.useCustomColors settings.geometry palette effects
        |> withWallpaper

    /// SystemEvents raises each notification from the thread that owns its hidden window and
    /// waits while every subscribing thread handles it - WinForms controls on the tab group
    /// threads included. That owner is the first STA thread to touch SystemEvents, i.e. the
    /// main thread, so a group thread waiting on the main thread deadlocked a theme change.
    /// Touched first from an MTA thread, SystemEvents runs its own thread. Call before any
    /// control is created.
    let moveSystemEventsOffMainThread() =
        let thread = System.Threading.Thread(fun () -> SystemEvents.InvokeOnEventsThread(Action ignore))
        thread.SetApartmentState(System.Threading.ApartmentState.MTA)
        thread.IsBackground <- true
        thread.Start()
        thread.Join()

    let startMonitoring dispatcher readWallpaper =
        refreshSystemTheme()
        let cache = new GlassWallpaperCache(dispatcher,readWallpaper,notifyChanged)
        System.Threading.Volatile.Write(&wallpaper,Some cache)
        let handler = UserPreferenceChangedEventHandler(fun _ e ->
            refreshSystemTheme()
            match e.Category with
            | UserPreferenceCategory.Desktop | UserPreferenceCategory.General | UserPreferenceCategory.Color
            | UserPreferenceCategory.VisualStyle | UserPreferenceCategory.Accessibility -> cache.Invalidate()
            | _ -> ()
            notifyChanged())
        let display = EventHandler(fun _ _ -> cache.Invalidate(); notifyChanged())
        SystemEvents.UserPreferenceChanged.AddHandler(handler)
        SystemEvents.DisplaySettingsChanged.AddHandler(display)
        { new IDisposable with
            member _.Dispose() =
                SystemEvents.UserPreferenceChanged.RemoveHandler(handler)
                SystemEvents.DisplaySettingsChanged.RemoveHandler(display)
                System.Threading.Volatile.Write(&wallpaper,None)
                (cache :> IDisposable).Dispose() }
