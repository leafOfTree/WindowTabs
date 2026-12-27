namespace Bemo
open System
open System.Drawing

/// The accent colour chosen in Windows' Settings, read on system notifications and kept, as a
/// control's paint must not read the registry.
module SystemAccent =
    /// The shades Windows derives from the accent, lightest first: Light3, Light2, Light1, the
    /// accent, Dark1, Dark2, Dark3. None when Windows has none saved.
    let read() =
        try
            use key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent")
            match (if isNull key then null else key.GetValue("AccentPalette")) with
            | :? (byte[]) as bytes when bytes.Length>=28 ->
                Some(Array.init 7 (fun index -> Color.FromArgb(int bytes.[index*4],int bytes.[index*4+1],int bytes.[index*4+2])))
            | _ -> None
        with _ -> None
    let mutable private shades = read()
    let refresh() = System.Threading.Volatile.Write(&shades,read())
    let private cached() = System.Threading.Volatile.Read(&shades)
    let private shade (snapshot:Color[] option) index fallback =
        match snapshot with
        | Some all -> all.[index]
        | None -> Color.FromRGB(fallback)
    /// The accent as WinUI fills with it: Dark1 on light pages, Light2 on dark ones, which keep
    /// text and marks on it readable. Windows' default blue when no accent is saved.
    let private fillFrom snapshot dark = if dark then shade snapshot 1 0x60CDFF else shade snapshot 4 0x005FB8
    let fill dark = fillFrom (cached()) dark
    /// The accent as WinUI writes text in it: Dark2 on light pages, Light3 on dark ones, a step
    /// further from the page than the fill, so a light accent such as gold stays legible.
    let text dark = if dark then shade (cached()) 0 0x99EBFF else shade (cached()) 5 0x003E92
    /// The accent itself, as chosen.
    let chosen() = shade (cached()) 3 0x0078D4
    /// An update on the SystemEvents thread must not mix two accents in one variant.
    let tokens dark =
        let snapshot = cached()
        shade snapshot 3 0x0078D4,fillFrom snapshot dark
    let resolve dark = function WindowsAccent -> chosen() | AdaptiveAccent -> fill dark
    let color dark = function FixedColor c -> c | AccentToken link -> resolve dark link
    let label = function WindowsAccent -> Strings.Themes.systemAccent | AdaptiveAccent -> Strings.Themes.adaptiveAccent
    let format = function WindowsAccent -> "@systemAccent" | AdaptiveAccent -> "@adaptiveAccent"
    let parse = function "@systemAccent" -> Some WindowsAccent | "@adaptiveAccent" -> Some AdaptiveAccent | _ -> None
