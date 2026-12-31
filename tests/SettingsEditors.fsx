// Run through tests/Run-Tests.ps1 -Suites SettingsEditors (STA + Application.Run).
// Uses in-memory settings; does not read or write real user preferences.
#r "System.Drawing"
#r "System.Windows.Forms"
#r @"Debug\Win32.dll"
#r @"Debug\WindowTabs.exe"
open System
open System.Drawing
open System.Windows.Forms
open System.Reflection
open System.IO
open Bemo.Json
open Bemo
type WindowCallback = delegate of IntPtr * IntPtr -> bool
module Native =
    [<System.Runtime.InteropServices.DllImport("kernel32.dll")>]
    extern uint32 GetCurrentThreadId()
    [<System.Runtime.InteropServices.DllImport("user32.dll")>]
    extern bool EnumThreadWindows(uint32 threadId, WindowCallback callback, IntPtr data)
let tryVisiblePopup() =
    let mutable result = None
    let callback = WindowCallback(fun hwnd _ ->
        match Control.FromHandle(hwnd) with
        | :? SettingsChoicePopup as p when p.Visible -> result <- Some p
        | _ -> ()
        true)
    Native.EnumThreadWindows(Native.GetCurrentThreadId(),callback,IntPtr.Zero) |> ignore
    result
/// A popup can need more than one pass of the message loop before it shows.
let visiblePopup what =
    let clock = Diagnostics.Stopwatch.StartNew()
    let mutable result = tryVisiblePopup()
    while result.IsNone && clock.ElapsedMilliseconds<2000L do
        Application.DoEvents()
        Threading.Thread.Sleep(5)
        result <- tryVisiblePopup()
    match result with
    | Some popup -> popup
    | None -> failwith (what+" did not open")

let mutable preferences = {
    geometry=Theme.defaultGeometry;legacyPalette=Theme.lightPalette
    lightPalette=Theme.lightPalette;darkPalette=Theme.darkPalette
    lightCustomPalette=Theme.lightPalette;darkCustomPalette=Theme.darkPalette
    mode=DarkTheme;useCustomColors=true;lightPreset="";darkPreset="";lightPresetDark=false;darkPresetDark=true;presetEdits=Map.empty; colorSources=Map.empty }
let settingValues = Collections.Generic.Dictionary<string,obj>(dict ["tabPosition",box "Horizontal";"tabColumnWidth",box SettingsCatalog.columnWidthDefault;"appTabColors",box(Map.empty<string,string>);"tabColorMode",box "Off";"tabColorStyle",box "Stripe";"numberLeaderKeys",box "123456789";"numberHotKeyModifier",box "Ctrl";"disabledNumberShortcutPaths",box(Set2<string>());"enabledNumberShortcutPaths",box(Set2<string>())])
do settingValues.["appGroupingRules"] <- box ([] : AppGroupingRule list)
do
    for key in ["tabAddButton";"tabBarMode";"unifiedBackground";"tabStacking"] do
        settingValues.[key] <- box (SettingsCatalog.choiceDefault key)
do settingValues.["activeTabIndicator"] <- box "Edge"
do settingValues.["tabCloseButton"] <- box "ActiveAndHover"
do settingValues.["groupBorderStyle"] <- box GroupBorderStyle.Default
do settingValues.["tabTextWeight"] <- box "Active"
do settingValues.["appGroupingTargets"] <- box ([] : AppGroupingTarget list)
let settings = { new ISettings with
    member _.saveGestureActions(gestures,triggers,order) =
        settingValues.["mouseGestures"] <- box gestures
        settingValues.["mouseTriggers"] <- box triggers
        settingValues.["globalGestureOrder"] <- box order
    member _.appearance = preferences
    member _.updateAppearance update = preferences <- update preferences; ThemeService.notifyChanged()
    member _.root
        with get() = JObject(JProperty("appGroupingRules",AppGroupingRules.write (settingValues.["appGroupingRules"] :?> AppGroupingRule list)),
                             JProperty("appGroupingTargets",AppGroupingRules.writeTargets (settingValues.["appGroupingTargets"] :?> AppGroupingTarget list)))
        and set(value) =
            settingValues.["appGroupingRules"] <- box(AppGroupingRules.read value)
            settingValues.["appGroupingTargets"] <- box(AppGroupingRules.readTargets value)
    member _.path = ""
    member _.getValue key = if settingValues.ContainsKey(key) then settingValues.[key] else box false
    member _.setValue args = let key,value = args in settingValues.[key] <- value
    member _.notifyValue _ _ = { new IDisposable with member _.Dispose() = () }
    member _.hotKey _ = None
    member _.setHotKey _ _ = () }
Services.register<ISettings>(settings)
let assertTrue condition message = if not condition then failwith message
/// Painting must not throw; how the result looks is left to the eye.
let paints (control:Control) what =
    use image = new Bitmap(max 1 control.Width,max 1 control.Height)
    let painted = try control.DrawToBitmap(image,Rectangle(Point.Empty,image.Size)); true with _ -> false
    assertTrue painted (what+" failed to paint")
let key (control:Control) k =
    control.GetType().GetMethod("OnKeyDown",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(control,[|box(KeyEventArgs(k))|]) |> ignore
let filterPress (control:Control) (at:Point) down =
    let mutable msg = Message.Create(control.Handle,down,IntPtr(1),IntPtr((at.Y <<< 16) ||| at.X))
    Application.FilterMessage(&msg)
let main() =
    // Exercise the same message filter as a physical click, without moving the desktop pointer.
    do
        use host = new Form(ShowInTaskbar=false,ClientSize=Size(520,130))
        use combo = new SettingsCombo([|"One";"Two"|],Left=10,Top=20,SelectedIndex=0,SearchCue=Some "Find")
        use other = new SettingsCombo([|"Yes";"No"|],Left=290,Top=20)
        host.Controls.AddRange [|combo :> Control;other|]
        host.Show()
        let mutable changes = 0
        combo.Chosen.Add(fun _ -> changes <- changes+1)
        let centre = Point(combo.Width/2,combo.Height/2)
        for down in [WindowMessages.WM_LBUTTONDOWN;WindowMessages.WM_LBUTTONDBLCLK] do
            combo.PerformClick()
            let popup = visiblePopup "Searchable list"
            assertTrue (filterPress combo centre down && not popup.Visible && changes=0 && combo.SelectedIndex=0)
                       "Pressing the open dropdown again did not just close it"
            assertTrue (not (filterPress combo centre WindowMessages.WM_LBUTTONDOWN)) "A closed list ate the next press"
        combo.PerformClick()
        let first = visiblePopup "First list"
        assertTrue (not (filterPress other centre WindowMessages.WM_LBUTTONDOWN)) "A different dropdown needed two clicks"
        other.PerformClick()
        let second = visiblePopup "Second list"
        assertTrue (not first.Visible && second<>first) "Opening another dropdown left the previous one open"
        other.PerformClick()
        assertTrue (not second.Visible) "Activating an open list from the keyboard did not close it"
        host.Close()
    // Opening the app list again replaces and disposes the one before; apps come with icons.
    do
        use host = new Form(ShowInTaskbar=false)
        use menu = new GroupingApplicationMenu(Owner=host)
        let notepad = Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.Windows,"notepad.exe")
        menu.UpdateApplications [notepad;"other.exe"]
        menu.Open(Rectangle(0,0,10,10),[])
        let initial = menu.Choice.Value
        menu.DropDown |> Option.iter(fun window -> window.Close())
        menu.Open(Rectangle(0,0,10,10),["other.exe"])
        assertTrue initial.IsDisposed "The app list leaked the drop-down it replaced"
        assertTrue (menu.Shown=[|notepad|] && menu.Choice.Value.ItemImages.Length=2
                    && menu.Choice.Value.ItemImages |> Array.forall(fun image -> not(isNull image)))
                   "The app list showed an app the group has, or its apps have no icons"
        assertTrue menu.Choice.Value.SearchCue.IsNone "A short app list opened under a search box"
        menu.DropDown |> Option.iter(fun window -> window.Close())
        // Many apps running: the list opens under a box that narrows it.
        menu.UpdateApplications [ for index in 1..12 -> sprintf "app%d.exe" index ]
        menu.Open(Rectangle(0,0,10,10),[])
        assertTrue (menu.Choice.Value.SearchCue.IsSome && menu.Choice.Value.MaxRows.IsNone && menu.Choice.Value.RowHeight.IsSome)
            "A long app list had no search box, cut its rows short or kept the settings' tall rows"
        menu.DropDown |> Option.iter(fun window -> window.Close())
        // Ctrl+Space uses the Ctrl+click path without moving the real pointer.
        let batches = ResizeArray<string list>()
        use multi = new GroupingApplicationMenu(Owner=host,pickMany=batches.Add)
        multi.UpdateApplications [ for index in 1..12 -> sprintf "app%d.exe" index ]
        let openList() =
            multi.Open(Rectangle(0,0,10,10),[])
            let controls = multi.DropDown.Value.Items |> Seq.cast<ToolStripItem> |> Seq.choose(function :? ToolStripControlHost as h -> Some h.Control | _ -> None)
            let list = controls |> Seq.pick(function :? SettingsListFrame as f -> Some f.List | _ -> None)
            let search = controls |> Seq.pick(function :? SettingsSearchBox as f -> Some f.Controls.[0] | _ -> None)
            list,search
        let list,search = openList()
        let footer = (multi.DropDown.Value.Items |> Seq.cast<ToolStripItem> |> Seq.last :?> ToolStripControlHost).Control
        let hint = footer.Controls |> Seq.cast<Control> |> Seq.pick(function :? Label as label -> Some label | _ -> None)
        let confirm = footer.Controls |> Seq.cast<Control> |> Seq.pick(function :? SettingsActionButton as button -> Some button | _ -> None)
        assertTrue (hint.Visible && hint.Text=tr Strings.AppRules.multiPickHint && not confirm.Visible) "The app list lacks its Ctrl-click hint"
        let toggle() = key list (Keys.Control ||| Keys.Space)
        toggle()
        assertTrue (confirm.Visible && not hint.Visible) "Selecting an app did not replace the hint with Confirm"
        toggle()
        assertTrue (hint.Visible && not confirm.Visible) "Clearing the selection did not restore the hint"
        search.Text <- "app8.exe"
        toggle()
        search.Text <- "app3.exe"
        toggle()
        toggle()
        search.Text <- "app5.exe"
        toggle()
        assertTrue (multi.DropDown.Value.Visible && batches.Count=0) "Ctrl closed the app list or saved a partial selection"
        assertTrue (confirm.Visible && confirm.Text.EndsWith "(2)" && confirm.Height>0) "Confirm did not reflect the filtered selection"
        confirm.PerformClick()
        assertTrue (not multi.DropDown.Value.Visible) "Confirm left the app list open"
        assertTrue (List.ofSeq batches=[["app8.exe";"app5.exe"]]) "App picks lost their order or identity across searches and toggles"
        let cancel,_ = openList()
        key cancel (Keys.Control ||| Keys.Space)
        key cancel Keys.Escape
        assertTrue (batches.Count=1) "Escape added the marked apps"
        let outside,_ = openList()
        key outside (Keys.Control ||| Keys.Space)
        multi.DropDown.Value.Close(ToolStripDropDownCloseReason.AppClicked)
        assertTrue (batches.Count=2 && batches.[1]=[multi.Shown.[0]]) "Clicking outside lost the marked apps"
        // An app's icon is the one its windows show, as in App rules above, not the exe's:
        // packaged apps carry a different one in the exe.
        use red = new Bitmap(32,32)
        do
            use g = Graphics.FromImage(red)
            g.Clear(Color.Red)
        use redIcon = Icon.FromHandle(red.GetHicon())
        host.Icon <- redIcon
        host.CreateControl()
        let shown = ApplicationNames.appIcon notepad (Some(OS().windowFromHwnd host.Handle))
        let pixel = match shown with Some(:? Bitmap as image) -> image.GetPixel(image.Width/2,image.Height/2) | _ -> Color.Empty
        shown |> Option.iter(fun image -> image.Dispose())
        assertTrue (pixel.R>200uy && pixel.G<50uy && pixel.B<50uy) (sprintf "An app's icon came from its exe rather than its window: %A" pixel)
    let installedPaths = [|@"C:\Program Files\RustDesk\rustdesk.exe";@"C:\Users\cl\AppData\Local\rustdesk\rustdesk.exe"|]
    assertTrue (AppIdentity.same installedPaths.[0] installedPaths.[1] && not(AppIdentity.same installedPaths.[0] @"C:\Other.exe"))
               "Application identity still depends on the installation directory"
    let found query = SettingsCatalog.all |> List.filter(SettingsCatalog.matches query) |> List.map(fun item -> item.id)
    let search = SettingsCatalog.createSearch SettingsCatalog.all
    let ranked query = search query |> Array.map(fun item -> item.id) |> Array.toList
    for query in ["start";"启动";"啟動";"起動";"실행"] do
        assertTrue (found query |> List.contains "new-tab") ("Lost a search term for opening another window: "+query)
    assertTrue (found "start" |> List.contains "settings-reset") "Descriptions are not matched inside words (restart)"
    // Keywords name the setting's own subject, not words that fit half the page.
    assertTrue (not (found "switcher" |> List.contains "search-tabs")) "Search tabs is found as an Alt+Tab switcher"
    // A short description is shown whole as the reason for the match, not cut to a piece of it.
    assertTrue (SettingsCatalog.searchEvidence "replaces" (SettingsCatalog.find "use-windowtabs-for-alt-tab") = [Strings.Settings.replaceAltTab.description.en])
               "A short description shown as the reason for a match was cut short"
    assertTrue (SettingsCatalog.searchRank "start" (SettingsCatalog.find "settings-reset") = 0) "A match inside a description word is not ranked last"
    assertTrue (found "启动" |> List.contains "launch-at-sign-in") "Chinese searches work across languages"
    let bothTerms = Set.intersect (set (found "start")) (set (found "windows"))
    assertTrue (bothTerms.Contains "launch-at-sign-in" && set (found "start windows") = bothTerms)
               "All query terms must match"
    assertTrue (SettingsCatalog.matchRanges "start" "Start and restart" = [|0,5;12,5|]) "Highlight includes matches inside words"
    let general = SettingsCatalog.all |> List.filter(fun item -> item.page=GeneralSettings && item.id<>"language") |> List.map(fun item -> item.id)
    assertTrue (found "general" = general) "Page names find their settings but not the sidebar language picker"
    assertTrue (general |> List.forall(fun id -> found "ge" |> List.contains id)) "Page names support partial matching"
    assertTrue (SettingsCatalog.matchRanges "ge" "General" = [|0,2|]) "Page-name matches are highlighted"
    assertTrue (found "WİNDOWS İLE BAŞLAT" |> List.contains "launch-at-sign-in") "Turkish uppercase search missed the startup setting"
    assertTrue (found "بدء التشغيل تلقائيا" |> List.contains "launch-at-sign-in") "Arabic search required optional marks"
    assertTrue (SettingsCatalog.matchRanges "مبدل لون" "مبدّل لون" = [|0,5;6,3|]) "Arabic marks shifted the settings highlights"
    assertTrue (found "runAtStartup" = ["launch-at-sign-in"]) "Settings-file keys find their setting"
    assertTrue (found "tray" |> List.contains "launch-at-sign-in") "Description words are not searched"
    assertTrue (SettingsCatalog.searchRank "tray" (SettingsCatalog.find "launch-at-sign-in") = 0) "A description-only match is not ranked last"
    assertTrue (found "边距" |> List.contains "tabIndentNormal") "Chinese captions or descriptions are not searched"
    Localization.setPreference "en"
    try
        for code,_,_ in Localization.languages do
            Localization.setPreference code
            let columns = ProgramView.columns()
            for column in List.tail columns do
                let width = TextRenderer.MeasureText(column.Header,SettingsUi.bodyFont()).Width
                assertTrue (width<=Dpi.scale column.Width-Dpi.scale 8) (code+" clips the heading "+column.Header)
            assertTrue (List.sumBy (fun (column:TreeListColumn) -> column.Width) columns <= 290)
                       (code+" leaves too little room for application names")
        Localization.setPreference "en"
        assertTrue (List.head (ranked "start") = "launch-at-sign-in") "A caption match is not listed first"
        assertTrue (List.head (ranked "TART") = "launch-at-sign-in") "Substrings ignore case and can start inside words"
        assertTrue (set (ranked "start windows")=bothTerms) "The index dropped matches across fields"
        let startup = SettingsCatalog.find "launch-at-sign-in"
        let mutable reads = 0
        let keywords = LocalizedText.Dynamic(fun _ -> reads <- reads+1; "cachedkeyword")
        let probe = SettingsCatalog.createSearch [{startup with text={startup.text with keywords=keywords}}]
        assertTrue (reads=0) "Creating the settings window loaded the search index"
        assertTrue ((probe "cachedkey").Length=1 && reads>0) "The first query did not index translated keywords"
        let firstReads = reads
        assertTrue ((probe "cachedkeyword").Length=1 && reads=firstReads) "Typing another character reloaded translations"
        let missing = SettingsCatalog.find "workspace-launch-missing"
        let translatedRank = SettingsCatalog.searchRank "start" missing
        Localization.setPreference "de"
        assertTrue (SettingsCatalog.matches "start" missing && SettingsCatalog.searchRank "start" missing > translatedRank)
                   "A translated caption should rank higher when it becomes visible"
        let german = found "start" |> List.sortByDescending(fun id -> SettingsCatalog.searchRank "start" (SettingsCatalog.find id))
        assertTrue (ranked "start"=german) "The settings index kept the previous language's caption order"
        Localization.setPreference "en"
        assertTrue (SettingsCatalog.searchEvidence "start" startup = []) "A match the caption shows is repeated below it"
        assertTrue (SettingsCatalog.searchEvidence "windows auto" startup = ["autostart"]) "A second term's keyword is not shown on its own"
        assertTrue (SettingsCatalog.searchEvidence "runatstartup" startup = ["runAtStartup"]) "A settings-file key match is not shown"
        assertTrue (SettingsCatalog.searchEvidence "tray" startup = [tr startup.text.description]) "A short description match is not shown whole"
        let margin = SettingsCatalog.find "tabIndentNormal"
        let longDescription = LocalizedText.ofRecord { LocalizedRecord.empty with en="Distance from the window edges. Centered tabs use it only once they fill the row." }
        let margin = {margin with text={margin.text with description=longDescription}}
        match SettingsCatalog.searchEvidence "row" margin with
        | [part] -> assertTrue (part.StartsWith("…") && part.EndsWith("they fill the row.") && part.Length<longDescription.en.Length)
                               (sprintf "A long description is not cut to the words around the match: %s" part)
        | other -> failwithf "A description match is not shown: %A" other
    finally Localization.setPreference "system"
    Application.EnableVisualStyles()
    // Hover text wraps a long file path, which has no spaces, instead of clipping it.
    do
        let path = @"C:\Users\someone\repository\WindowTabs\WtProgram\bin\Debug\WindowTabsCrash.log"
        let width = 220
        let measure (line:string) = TextRenderer.MeasureText(line,SettingsUi.bodyFont(),Size(Int32.MaxValue,Int32.MaxValue),TextFormatFlags.NoPrefix).Width
        let lines = SettingsTextWrap.lines path (SettingsUi.bodyFont()) width
        assertTrue (lines.Length>1 && lines |> List.forall(fun line -> measure line<=width)) "A long path is not wrapped to the width"
        assertTrue (String.concat "" lines = path) "Wrapping a path lost characters"
        assertTrue (lines |> List.take (lines.Length-1) |> List.forall(fun line -> line.EndsWith("\\"))) "A path is not broken after its separators"
        assertTrue (SettingsTextWrap.lines "Short text" (SettingsUi.bodyFont()) width = ["Short text"]) "Text that fits is wrapped"
        let sentence = SettingsTextWrap.lines "Words wrap at spaces when the line runs out of room" (SettingsUi.bodyFont()) 150
        assertTrue (sentence.Length>1 && sentence |> List.forall(fun line -> not (line.StartsWith(" ") || line.EndsWith(" ")))) "A sentence is not wrapped at spaces"
        // The App rules hint used to leave only its final full stop on the second line.
        let hint = Strings.Settings.enableTabsByDefault.description.zh
        let split = hint.IndexOf('。')+1
        let wrapBeforeLast (text:string) =
            let limit = measure (text.Substring(0,text.Length-1))
            let wrapped = SettingsTextWrap.lines text (SettingsUi.bodyFont()) limit
            assertTrue (String.concat "" wrapped=text && wrapped |> List.forall(fun line -> measure line<=limit))
                       (sprintf "Wrapping lost text or exceeded the width: %A" wrapped)
            wrapped
        let last = hint.Substring(split)
        assertTrue (wrapBeforeLast hint = [hint.Substring(0,split);last]) "The App rules hint did not wrap between its two sentences"
        assertTrue (wrapBeforeLast last |> List.forall(fun line -> not (line.StartsWith("。")))) "A full stop started a line in a long sentence"
    let number = new SettingsNumberInput(Minimum= -10M,Maximum=100M,Value=10M)
    let numberText = number.Controls |> Seq.cast<Control> |> Seq.pick(function :? TextBox as t -> Some t | _ -> None)
    numberText.Text <- "500"
    key numberText Keys.Enter
    assertTrue (number.Value=100M) "Numeric maximum"
    numberText.Text <- "invalid"
    key numberText Keys.Enter
    assertTrue (number.Value=100M && numberText.Text="100") "Invalid numeric input"
    numberText.Text <- "-8"
    key numberText Keys.Enter
    key numberText Keys.Down
    assertTrue (number.Value= -9M) "Negative input and arrow step"
    // A number in range is the value as typed, so Esc keeps it rather than bring back the one before.
    let mutable changes = 0
    number.ValueChanged.Add(fun _ -> changes <- changes+1)
    numberText.Text <- "42"
    assertTrue (number.Value=42M && changes=1) "A typed number waited for Enter"
    key numberText Keys.Escape
    assertTrue (numberText.Text="42" && number.Value=42M) "Esc brought back the number from before typing"
    // − and + leave the keys in the box, so Esc and Enter still reach it.
    do
        use host = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-3000,-3000))
        host.Controls.Add(number)
        host.Show()
        let plus = number.Controls |> Seq.cast<Control> |> Seq.find(fun control -> control.Text="+")
        plus.Focus() |> ignore
        typeof<Control>.GetMethod("OnClick",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(plus,[|box EventArgs.Empty|]) |> ignore
        assertTrue (number.Value=43M && numberText.Focused) "After + the keys stayed on the button, where Esc did nothing"
        host.Controls.Remove(number)
        // − and + sit on the middle of their buttons, the same room on every side.
        for sign in ['−';'+'] do
            use button = new SettingsActionButton(Text=string sign,Sign=sign,Size=Size(Dpi.scale 26,Dpi.scale 26))
            host.Controls.Add(button)
            use image = new Bitmap(button.Width,button.Height)
            button.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            let inset = Dpi.scale 5
            let fill = image.GetPixel(inset,inset)
            let inked = [ for y in inset..button.Height-1-inset do
                            for x in inset..button.Width-1-inset do
                                if image.GetPixel(x,y)<>fill then yield x,y ]
            let xs,ys = List.map fst inked,List.map snd inked
            let left,right = List.min xs,button.Width-1-List.max xs
            let top,bottom = List.min ys,button.Height-1-List.max ys
            assertTrue (abs(left-right)<=1 && abs(top-bottom)<=1) (sprintf "%c sat off its button's middle: %d/%d across, %d/%d down" sign left right top bottom)
            host.Controls.Remove(button)
    number.Dispose()
    let input = new SettingsColorInput()
    let colorEditor = input :> IPropEditor
    let colorText = input.Controls |> Seq.cast<Control> |> Seq.pick(function :? TextBox as t -> Some t | _ -> None)
    let mutable changes = 0
    colorEditor.changed.Add(fun _ -> changes <- changes+1)
    colorText.Text <- "#00ab0f"
    key colorText Keys.Enter
    assertTrue ((unbox<Color> colorEditor.value).ToArgb()=Color.FromArgb(0,171,15).ToArgb()) "Hex edit"
    assertTrue (colorText.Text="#00AB0F") "Hex padding"
    key colorText Keys.Enter
    assertTrue (changes=1) "No-op edit"
    colorText.Text <- "#NOTHEX"
    key colorText Keys.Enter
    assertTrue (colorText.Text="#00AB0F" && changes=1) "Invalid colour input"
    colorText.Text <- "#0af"
    key colorText Keys.Enter
    assertTrue (colorText.Text="#00AAFF" && changes=2) "Three-digit hex is not expanded"
    colorEditor.value <- box Color.Red
    input.ApplyTheme()
    let surface = (SettingsColors.current()).surface.ToArgb()
    assertTrue ((SettingsHsv.color 120.0 1.0 1.0).ToArgb()=Color.Lime.ToArgb()) "HSV green"
    assertTrue ((SettingsHsv.color 240.0 1.0 1.0).ToArgb()=Color.Blue.ToArgb()) "HSV blue"
    input.Dispose()
    // A custom tab colour is picked in a window centred over the window being coloured. As a
    // drop-down it never heard of a click in another app and stayed open; now going to another
    // window keeps the colour, and Esc gives back the old one.
    do
        let screen = Screen.PrimaryScreen.WorkingArea
        let area = Rectangle(screen.Left+40,screen.Top+30,min 700 (screen.Width-80),min 560 (screen.Height-60))
        let open' () =
            let picked = ResizeArray<Color>()
            let results = ResizeArray<bool>()
            let window = new ColorPickerWindow(Color.Red,Area=area)
            window.Changed.Add(picked.Add)
            window.Finished.Add(results.Add)
            window.Show()
            Application.DoEvents()
            window,picked,results
        let window,picked,results = open'()
        let centre (r:Rectangle) = r.Left+r.Width/2,r.Top+r.Height/2
        assertTrue (centre window.Bounds |> fun (x,y) -> abs(x-fst(centre area))<=1 && abs(y-snd(centre area))<=1)
                   (sprintf "The colour picker at %A is not centred over %A" window.Bounds area)
        let code = window.Picker.CodeBox.Value
        // The code spans the swatch rows above it. Cancel sat 5px from it and read as part of it;
        // no other colour box has buttons, so the window has none.
        let swatches = window.Picker.Controls |> Seq.cast<Control> |> Seq.filter(fun c -> c.GetType()=typeof<Button>) |> Seq.toList
        let field = code.Parent
        assertTrue (field.Left=(swatches |> List.map(fun c -> c.Left) |> List.min) && field.Right=(swatches |> List.map(fun c -> c.Right) |> List.max))
                   (sprintf "The colour picker's code does not line up with its swatches: %A" field.Bounds)
        assertTrue (window.Picker.Controls |> Seq.cast<Control> |> Seq.forall(fun c -> not (c :? SettingsActionButton))) "The colour picker shows buttons"
        assertTrue ((new SettingsColorPicker()).CodeBox.IsNone) "The picker dropping from a colour field shows buttons"
        // The square's top row is full brightness and its left column grey; wrapping gradients
        // drew a black line along the top and a line of the hue down the left.
        do
            use square = new SettingsColorPicker(Color=Color.Cyan)
            use image = new Bitmap(square.Width,square.Height)
            square.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            let inset = Dpi.scale 6
            let top,left = image.GetPixel(square.Width/2,inset),image.GetPixel(inset,square.Height/3)
            assertTrue (max top.R (max top.G top.B)>200uy) (sprintf "The colour square's top edge is dark: %A" top)
            assertTrue (abs(int left.R-int left.G)<16 && abs(int left.G-int left.B)<16) (sprintf "The colour square's left edge is not grey: %A" left)
        code.Text <- "#00AB0F"
        assertTrue (picked |> Seq.exists(fun c -> c.ToArgb()=Color.FromArgb(0,171,15).ToArgb())) "A typed colour was not previewed"
        code.Text <- "#00A"
        assertTrue (picked.Count=1) "A code still being typed was taken as a colour"
        // A short code is a colour once the picker closes on it: #EEE typed then OK was dropped.
        code.Text <- "#EEE"
        use other = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000))
        other.Show()
        other.Activate()
        Application.DoEvents()
        assertTrue (List.ofSeq results=[true] && window.IsDisposed) (sprintf "Going to another window did not close the colour picker keeping its colour: %A" (List.ofSeq results))
        assertTrue (picked.[picked.Count-1].ToArgb()=Color.FromArgb(0xEE,0xEE,0xEE).ToArgb()) (sprintf "A short code typed before closing was not kept: %A" (Seq.last picked))
        let window,_,results = open'()
        let esc = typeof<Form>.GetMethod("ProcessCmdKey",Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic)
        esc.Invoke(window,[|box(Message());box Keys.Escape|]) |> ignore
        Application.DoEvents()
        assertTrue (List.ofSeq results=[false] && window.IsDisposed) "Esc did not close the colour picker giving the colour back"
        let window,_,results = open'()
        let sources = ResizeArray<ThemeColorToken>()
        window.TokenChanged.Add(sources.Add)
        let linked source = window.Picker.Controls.Find("tab-color-"+source,true).[0] :?> SettingsRadio
        let accent = linked "windows"
        assertTrue (accent.Parent.Top>=window.Picker.CodeBox.Value.Parent.Bottom && accent.Parent.Bottom<=window.Picker.Height)
                   "System colour sources cover the hex field or extend below the tab picker"
        accent.PerformClick()
        assertTrue (List.ofSeq sources=[AccentToken WindowsAccent] && window.Picker.CodeBox.Value.Text=SettingsHex.format (SystemAccent.chosen()))
                   "The tab picker replaced a Windows source with a fixed RGB"
        (linked "adaptive").PerformClick()
        assertTrue (Seq.last sources=AccentToken AdaptiveAccent && (linked "adaptive").Checked) "Adaptive link was not previewed"
        window.Picker.CodeBox.Value.Text <- "#12ABCD"
        assertTrue ((linked "fixed").Checked && Seq.last sources=FixedColor(Color.FromArgb(18,171,205))) "Typing a code left a tab linked"
        esc.Invoke(window,[|box(Message());box Keys.Enter|]) |> ignore
        Application.DoEvents()
        assertTrue (List.ofSeq results=[true] && window.IsDisposed) "Enter did not close the colour picker keeping its colour"

    for mode,name in [DarkTheme,"dark";LightTheme,"light"] do
        preferences <- { preferences with mode=mode }
        use form = new Form(ClientSize=Size(920,1040),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false,Font=SettingsUi.bodyFont())
        let view = AppearanceView() :> ISettingsView
        form.Controls.Add(view.control)
        SettingsUi.apply form
        form.Show()
        Application.DoEvents()
        SettingsUi.apply form
        // The colour of a tab asking for attention is set from the palette alone.
        assertTrue (view.control.Controls.Find("tabFlashBgColor",true).Length=0) "The Appearance page shows the color of a tab asking for attention"
        let all = view.control.Controls.Find("tabTextColor",true)
        let layoutIds = ["tabHeight";"tabMaxWidth";"tabOverlap";"tabIndentNormal";"tabColumnWidth"]
        let layoutRows = layoutIds |> List.map(fun id -> view.control.Controls.Find(id,true).[0].Parent)
        let layoutCard = layoutRows.Head.Parent :?> TableLayoutPanel
        assertTrue (layoutRows |> List.forall(fun row -> row.Parent=layoutCard)) "Tab layout settings are split across cards"
        assertTrue (layoutRows |> List.map layoutCard.GetRow = [0..4]) "Vertical tab width is not last in tab layout"
        let preset = view.control.Controls.Find("palette-preset",true).[0] :?> SettingsCombo
        let themes = ThemeRegistry.all() |> List.toArray
        assertTrue (preset.ItemColors.Length=themes.Length+1) "The dropdown hid themes with just one variant"
        let beforeSwitch = preferences
        settings.updateAppearance(fun s -> {s with mode=if mode=DarkTheme then LightTheme else DarkTheme})
        Application.DoEvents()
        assertTrue (preset.ItemColors.Length=themes.Length+1 && preset.ItemText(10)=tr themes.[10].name)
                   "Switching the interface mode hid a single-variant theme"
        settings.updateAppearance(fun _ -> beforeSwitch)
        Application.DoEvents()
        assertTrue (preset.ItemColors.Length=themes.Length+1 && preferences=beforeSwitch) "Refreshing the dropdown changed a profile"
        // The closed field grows with the selected name independently of the popup.
        let compact = preset.Width
        let coding = view.control.Controls.Find("tab-color-mode",true).[0]
        let left (c:Control) = c.PointToScreen(Point.Empty).X
        assertTrue (left preset=left coding) (sprintf "Short theme starts at %d, colour coding at %d" (left preset) (left coding))
        let longest = themes |> Array.mapi(fun i theme -> i,TextRenderer.MeasureText(tr theme.name,preset.Font).Width) |> Array.maxBy snd
        preset.SelectedIndex <- fst longest
        Application.DoEvents()
        assertTrue (preset.Width>compact && preset.Width<=Dpi.scale 250 &&
                    preset.Width>=min (Dpi.scale 250) (snd longest+Dpi.scale 80)) "A long theme did not expand the compact field"
        settings.updateAppearance(fun _ -> beforeSwitch)
        Application.DoEvents()
        // Filled by automatic colours, tabs ignore the background rows: hide them, and judge
        // readability on the automatic colours, which give way to the text.
        let comboNamed name = view.control.Controls.Find(name,true).[0] :?> SettingsCombo
        let backgroundRows = ["tabTextColor";"tabActiveBgColor";"tabHighlightBgColor";"tabNormalBgColor"] |> List.map(fun id -> view.control.Controls.Find(id,true).[0].Parent :?> SettingsRow)
        let note = view.control.Controls.Find("contrast-note",true).[0]
        let comparison = view.control.Controls.Find("contrast-comparison",true).[0] :?> ContrastComparison
        let savedPalettes = preferences.lightPalette,preferences.darkPalette
        settings.updateAppearance(fun s -> {s with lightPalette={s.lightPalette with tabTextColor=Color.FromRGB(0x929292)}
                                                   darkPalette={s.darkPalette with tabTextColor=Color.FromRGB(0x929292)}})
        Application.DoEvents()
        (comboNamed "tab-color-style").SelectedIndex <- 0
        (comboNamed "tab-color-mode").SelectedIndex <- 1
        Application.DoEvents()
        assertTrue (backgroundRows |> List.forall(fun row -> row.Collapsed)) "Background rows stay shown while automatic colours fill every tab"
        let codingNote = view.control.Controls.Find("colors-by-coding",true).[0]
        assertTrue (preset.Parent.Visible && not preset.Visible && not (backgroundRows.Head.Parent.Visible)) "Tab colours lost its heading, or kept its presets and colours, while automatic colours fill every tab"
        assertTrue (codingNote.Visible && codingNote.Text=tr Strings.Appearance.colorsByCoding) "Tab colours does not say why its colours are not offered"
        // Marked as the app's own word by a bar down its left side.
        do
            use image = new Bitmap(codingNote.Width,codingNote.Height)
            codingNote.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "notice-%A.png" mode))
            assertTrue (image.GetPixel(1,image.Height/2).ToArgb()=(SettingsColors.current()).accent.ToArgb() && codingNote.Padding.Left>=Dpi.scale 8)
                       "A notice has no bar down its left side"
        assertTrue (not note.Visible) "Filled tabs, white by design, still explain an adjustment"
        assertTrue (comparison.Samples.IsEmpty && not comparison.Visible) "Filled tabs list a sample for every adjusted colour"
        (comboNamed "tab-color-mode").SelectedIndex <- 0
        Application.DoEvents()
        assertTrue (backgroundRows |> List.forall(fun row -> not row.Collapsed)) "Background rows stay hidden with colour coding off"
        assertTrue (preset.Visible && backgroundRows.Head.Parent.Visible && not codingNote.Visible) "Tab colours stays put away with colour coding off"
        assertTrue (note.Text=tr Strings.Appearance.textAdjusted && not comparison.Samples.IsEmpty) "Colour coding off no longer explains adjusted text"
        settings.updateAppearance(fun s -> {s with lightPalette=fst savedPalettes;darkPalette=snd savedPalettes})
        (comboNamed "tab-color-style").SelectedIndex <- 1
        Application.DoEvents()
        let otherPalette = if mode=DarkTheme then preferences.lightPalette else preferences.darkPalette
        for index in [1..themes.Length-1] @ [0] do
            preset.SelectedIndex <- index
            Application.DoEvents()
            assertTrue (preset.SelectedIndex=index) "Preset selection survives refresh"
            assertTrue (PaletteEditing.selection (mode=DarkTheme) preferences=Some themes.[index].id) "Dropdown index chose the wrong theme key"
            let expected = ThemeRegistry.availableSide (mode=DarkTheme) themes.[index]
            assertTrue (preferences.mode=mode && ThemePresets.variantForProfile (mode=DarkTheme) preferences=expected)
                       "Quick choice changed modes or used an unavailable variant"
            assertTrue ((if mode=DarkTheme then preferences.lightPalette else preferences.darkPalette)=otherPalette) "Preset preserves other theme"
        let color = all.[0] :?> SettingsColorInput
        let swatch = color.Controls |> Seq.cast<Control> |> Seq.pick(function :? Button as b -> Some b | _ -> None)
        for _ in 1..3 do
            swatch.PerformClick()
            Application.DoEvents()
            let popup = visiblePopup "Colour popup"
            let picker = (popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsColorPicker
            let other = if mode=DarkTheme then preferences.lightPalette else preferences.darkPalette
            let swatches = picker.Controls |> Seq.cast<Control> |> Seq.choose(function :? Button as button -> Some button | _ -> None) |> Seq.toArray
            // The greys the looks are made of, then the tab menu's own colours.
            assertTrue (swatches.Length=16) "Picker is missing its quick colours"
            // Greys from black to white in even steps, each well apart from the next.
            let greys = swatches.[0..7] |> Array.map(fun swatch -> int swatch.BackColor.R)
            assertTrue (greys.[0]=0 && greys.[7]=255 && (greys |> Array.pairwise |> Array.forall(fun (a,b) -> b-a>=30))) "The picker's greys are too close to tell apart"
            assertTrue (swatches.[8].BackColor.ToArgb()=(Theme.tabPalette false).[List.head Theme.tabColorOrder].ToArgb()) "The picker's colours are not the tab menu's"
            do
                use image = new Bitmap(picker.Width,picker.Height)
                picker.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "color-picker-%A.png" mode))
            for index,expected in [0,Color.Black;7,Color.White] do
                swatches.[index].Focus() |> ignore
                swatches.[index].PerformClick()
                Application.DoEvents()
                assertTrue (not swatches.[index].Focused) "A common colour kept the keys away from the picker"
                let edited = if mode=DarkTheme then preferences.darkPalette else preferences.lightPalette
                assertTrue (picker.Color.ToArgb()=expected.ToArgb() && edited.tabTextColor.ToArgb()=expected.ToArgb()) "Common colour did not commit immediately"
            picker.Color <- Color.Blue
            key picker Keys.Down
            Application.DoEvents()
            let edited = if mode=DarkTheme then preferences.darkPalette else preferences.lightPalette
            assertTrue (edited.tabTextColor.B>240uy && edited.tabTextColor.R=0uy) "Live picker edit"
            assertTrue (preset.SelectedIndex=0) "Editing a preset's colour switched away from it"
            assertTrue ((if mode=DarkTheme then preferences.lightPalette else preferences.darkPalette)=other) "Other theme preserved"
            paints popup "The colour picker"
            popup.Close(ToolStripDropDownCloseReason.AppClicked)
            Application.DoEvents()
            assertTrue (not popup.Visible && not popup.IsDisposed) "Popup reusable after outside close"
            assertTrue form.Visible "Owner remains visible"
        swatch.PerformClick()
        let opened = visiblePopup "Reopened colour picker"
        assertTrue (filterPress swatch (Point(swatch.Width/2,swatch.Height/2)) WindowMessages.WM_LBUTTONDOWN &&
                    not opened.Visible && not opened.IsDisposed) "Pressing the swatch again did not close its reusable picker"
        // A colour edit redraws the preview's tabs, not the whole window drawn around them.
        let preview = view.control.Controls.Find("tab-preview",true).[0]
        let redrawn = Collections.Generic.List<Rectangle>()
        let before = preferences
        do
            use _ = preview.Invalidated.Subscribe(fun e -> redrawn.Add(e.InvalidRect))
            settings.updateAppearance(fun s ->
                if mode=DarkTheme then {s with darkPalette={s.darkPalette with tabNormalBgColor=Color.Teal}}
                else {s with lightPalette={s.lightPalette with tabNormalBgColor=Color.Teal}})
            Application.DoEvents()
        assertTrue (redrawn.Count>0 && redrawn |> Seq.forall(fun bounds -> bounds.Height<preview.Height/2)) "A colour edit redraws the whole preview"
        preferences <- before
        ThemeService.notifyChanged()
        Application.DoEvents()
        let rec findReset (control:Control) =
            if control.Text=tr Strings.Appearance.resetColors then Some(control :?> Button)
            else control.Controls |> Seq.cast<Control> |> Seq.tryPick findReset
        let active() = if mode=DarkTheme then preferences.darkPalette else preferences.lightPalette
        let custom() = if mode=DarkTheme then preferences.darkCustomPalette else preferences.lightCustomPalette
        let isBlue (p:TabPalette) = p.tabTextColor.B>240uy && p.tabTextColor.R=0uy
        let defaults = if mode=DarkTheme then Theme.darkPalette else Theme.lightPalette
        let same (a:TabPalette) (b:TabPalette) = a.tabTextColor.ToArgb()=b.tabTextColor.ToArgb() && a.tabNormalBgColor.ToArgb()=b.tabNormalBgColor.ToArgb()
        // The edit belongs to the Default preset: Custom is untouched, and the preset keeps it.
        assertTrue (not (isBlue (custom()))) "Editing a preset changed the Custom palette"
        preset.SelectedIndex <- 1
        Application.DoEvents()
        assertTrue (not (isBlue (active()))) "Another preset shows the edit"
        preset.SelectedIndex <- 0
        Application.DoEvents()
        assertTrue (isBlue (active()) && preset.SelectedIndex=0) "A preset lost its edit after switching away"
        let name = tr themes.[0].name
        assertTrue (preset.Text=name+"*" && preset.ItemText(1)=tr themes.[1].name)
                   (sprintf "Edited preset is not marked: %s" preset.Text)
        // Reset restores the chosen preset's own colours, and it stays chosen.
        (findReset view.control).Value.PerformClick()
        Application.DoEvents()
        assertTrue (same (active()) defaults && preset.SelectedIndex=0 && preset.Text=name) "Reset did not restore the preset or its name"
        preset.SelectedIndex <- 1
        Application.DoEvents()
        preset.SelectedIndex <- 0
        Application.DoEvents()
        assertTrue (same (active()) defaults) "Reset edit came back"
        // Editing while Custom is chosen changes Custom, typed in the short hex form.
        preset.SelectedIndex <- themes.Length
        Application.DoEvents()
        let colorText = color.Controls |> Seq.cast<Control> |> Seq.pick(function :? TextBox as t -> Some t | _ -> None)
        colorText.Text <- "#f00"
        key colorText Keys.Enter
        Application.DoEvents()
        assertTrue (custom().tabTextColor.ToArgb()=Color.Red.ToArgb() && active().tabTextColor.ToArgb()=Color.Red.ToArgb()
                    && preset.SelectedIndex=themes.Length) "Custom did not take the edit"
        preset.SelectedIndex <- 0
        Application.DoEvents()
        (findReset view.control).Value.PerformClick()
        Application.DoEvents()
        let gap = view.control.Controls.Find("tabOverlap",true).[0] :?> SettingsNumberInput
        gap.Value <- 6M
        Application.DoEvents()
        assertTrue (preferences.geometry.overlap= -6 && gap.Minimum=0M) "Tab gap is shown positive and stored negative"
        preferences <- {preferences with geometry=Theme.defaultGeometry}
        paints form "The appearance page"
        form.Close()

    // Shortcut recorder: encoding, recording, rejection and the rendered page.
    assertTrue (SettingsShortcut.parts 3623=["Ctrl";"Alt";"→"]) "Default shortcut decodes"
    assertTrue (SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.Right)=3623) "Shortcut encodes like the hotkey control"
    assertTrue (not (SettingsShortcut.isAcceptable (Keys.Shift ||| Keys.A)) && SettingsShortcut.isAcceptable Keys.F7) "Shortcut needs Ctrl or Alt"
    assertTrue (SettingsShortcut.text 1614="Ctrl+Alt+N" && SettingsShortcut.text 0="") "Menus show shortcuts as Ctrl+Alt+N"
    let hotKeys = Collections.Generic.Dictionary<string,int>(dict ["nextTab",3623;"prevTab",3621;"searchTabs",0;"newTab",0;"closeTab",0;"numberLeader",SettingsCatalog.shortcutDefault "numberLeader"])
    let rejected = SettingsShortcut.encode (Keys.Control ||| Keys.B)
    let grouping = Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
    let mouse = Event<int32 * IntPtr>()
    // One group made by dragging tabs, as the program remembers it, and the ones taken apart.
    // An open window with an icon of its own stands for the Downloads folder.
    let openWindow = new Form(ShowInTaskbar=false,Icon=SystemIcons.Information)
    openWindow.CreateControl()
    let draggedTogether() = [4711,"",["NOTEPAD.EXE","Notes - Notepad",IntPtr.Zero,GroupRestoreStatus.Remembered;"EXPLORER.EXE","Downloads",openWindow.Handle,GroupRestoreStatus.SharedTitle]]
    let handMade = ref (draggedTogether())
    let windowKeys : WindowShortcut list ref = ref []
    let groupKeys : GroupShortcut list ref = ref []
    let ungrouped = Collections.Generic.List<int>()
    let activatedWindows = Collections.Generic.List<IntPtr>()
    let regrouped = Collections.Generic.List<string>()
    Services.register<IProgram>({new IProgram with
        member _.version = "test"
        member _.isFirstRun = false
        member _.refresh() = ()
        member _.regroupApplications paths = regrouped.AddRange paths
        member _.shutdown() = ()
        member _.setWindowNameOverride _ = ()
        member _.getWindowNameOverride _ = None
        member _.getTabIconLayout _ = TabIconLayout.CustomMain
        member _.setTabIconLayouts(_,_) = ()
        member _.getTabIcon _ = None
        member _.setTabIcons(_,_) = ()
        member _.getTabColorOverride _ = None
        member _.setTabColorOverrides _ = ()
        member _.getTabColor(_,_) = None
        member _.getTabColors(hwnds,_) = hwnds |> List.map(fun _ -> None)
        member _.getGroupColor _ = None
        member _.setGroupColor _ = ()
        member _.canKeepGroupColor _ = false
        member _.handMadeGroups() = handMade.Value
        member _.ungroupHandMade id =
            ungrouped.Add id
            handMade.Value <- handMade.Value |> List.filter(fun (group,_,_) -> group<>id)
        member _.groupIcon _ = None
        member _.setGroupIcon(_,_) = ()
        member _.appWindows = List2()
        member _.autoGroupingForApp path =
            { selected=lock grouping (fun () -> grouping.Contains path)
              editable=not (AppGroupingRules.hasEnabled (settingValues.["appGroupingRules"] :?> AppGroupingRule list) path) }
        member _.setAutoGroupingEnabled path enabled =
            lock grouping (fun () -> (if enabled then grouping.Add path else grouping.Remove path) |> ignore)
        member _.tabAppearanceInfo = ThemeService.currentAppearance()
        member _.setHotKey key value = (if value<>rejected then hotKeys.[key] <- value); value<>rejected
        // Shortcuts the test never set, such as the unbound split-view keys, read as none.
        member self.tabMenuState path = TabMenuState.read self Services.filter path
        member _.getHotKey key = match hotKeys.TryGetValue key with | true,value -> value | _ -> 0
        member _.newTab _ = ()
        member _.activateWindow hwnd = activatedWindows.Add hwnd
        member _.suspendTabMonitoring() = ()
        member _.resumeTabMonitoring() = ()
        member _.llMouse = mouse.Publish
        member _.windowCandidates _ = []
        member _.switchGroupWindows _ = ()
        member _.toggleSearch _ = ()
        member _.saveGroupTemplate _ = ()
        member _.openGroupTemplate _ = ()
        member _.editGroupTemplate _ = ()
        member _.saveWorkspace() = ()
        member _.restoreWorkspace() = ()
        member _.restoreWorkspaceNamed _ = ()
        member _.moveTabTargets _ = []
        member _.detachTab _ = ()
        member _.editGroups _ = ()
        member _.windowShortcuts() = windowKeys.Value
        member _.setWindowShortcut shortcut =
            windowKeys.Value <- WindowShortcuts.set windowKeys.Value shortcut
            true
        member _.customCommands() = [{ id="demo"; name="Demo"; target="demo.exe"; args=""; hidden=false; code=0; autofill=None }]
        member _.saveCustomCommand command = command.code<>rejected
        member _.deleteCustomCommand _ = ()
        member _.groupShortcuts() = groupKeys.Value
        member _.setGroupShortcut shortcut =
            groupKeys.Value <- GroupShortcuts.set groupKeys.Value shortcut
            true
        member _.shortcutHolder _ = None})
    let command (control:Control) (keys:Keys) =
        let mutable msg = Message()
        let processKey = control.GetType().GetMethod("ProcessCmdKey",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public,null,[|typeof<Message>.MakeByRefType();typeof<Keys>|],null)
        unbox<bool>(processKey.Invoke(control,[|box msg;box keys|]))
    for mode,name in [DarkTheme,"dark";LightTheme,"light"] do
        hotKeys.["searchTabs"] <- 0
        hotKeys.["newTab"] <- 0
        preferences <- { preferences with mode=mode }
        use form = new Form(ClientSize=Size(920,560),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false,Font=SettingsUi.bodyFont())
        let view = HotKeyView() :> ISettingsView
        form.Controls.Add(view.control)
        SettingsUi.apply form
        form.Show()
        let restoreButton = form.Controls.Find("restore-shortcuts",true).[0] :?> Button
        Application.DoEvents()
        let next = view.control.Controls.Find("next-tab",true).[0] :?> SettingsShortcutInput
        let customCard = form.Controls.Find("custom-commands",true).[0]
        let rec shortcutBox (parent:Control) =
            parent.Controls |> Seq.cast<Control> |> Seq.tryPick(function :? SettingsShortcutInput as box -> Some box | child -> shortcutBox child)
        let custom = (shortcutBox customCard).Value
        let customRow = custom.Parent :?> SettingsRow
        let labels = customRow.GetControlFromPosition(0,0) :?> TableLayoutPanel
        let heading = labels.GetControlFromPosition(0,0)
        let actions = heading.Controls.[1]
        let path = labels.GetControlFromPosition(0,1) :?> SettingsEllipsisLabel
        assertTrue (actions.Left>=heading.Controls.[0].Right && actions.Controls.Count=2 &&
                    (actions.Controls |> Seq.cast<Control> |> Seq.forall(fun button -> button :? SettingsIconButton)) &&
                    path.SingleLine && path.Height=path.Font.Height && customRow.Padding.Left>0 &&
                    abs(custom.Top+custom.Bottom-labels.Top-labels.Bottom)<=2)
                   "Custom commands should place actions beside the title and center the shortcut"
        let taken = tr (Strings.Shortcuts.takenFrom "Another custom command")
        custom.Notice(taken)
        let notice = customRow.GetControlFromPosition(0,1)
        assertTrue (not custom.ShowsMessage && notice.Text.Contains(taken) && notice.Top>=custom.Bottom &&
                    customRow.GetColumnSpan(notice)=2) "Shortcut transfer notice did not use the full row below the input"
        custom.StartRecording()
        command custom (Keys.Control ||| Keys.B) |> ignore
        assertTrue (custom.Shortcut=0 && not custom.ShowsMessage && notice.Text.Contains(tr Strings.Shortcuts.inUse) && custom.Message=Some(tr Strings.Shortcuts.inUse))
                   "The custom command did not show why Windows refused its shortcut"
        // The palette and the window search lead the page on a card of their own, listed once,
        // the palette first.
        do
            let entry = view.control.Controls.Find("start-here",true).[0]
            let tops =
                [ for id in ["command-palette";"search-tabs";"switch-groups"] do
                    let found = view.control.Controls.Find(id,true) |> Array.filter(fun control -> control :? SettingsShortcutInput)
                    assertTrue (found.Length=1 && entry.Contains found.[0]) (sprintf "%s is not on the page's first card, once" id)
                    yield entry.PointToClient(found.[0].PointToScreen(Point.Empty)).Y ]
            assertTrue (tops.[0] < tops.[1] && tops.[1] < tops.[2]) "The start-here shortcuts are not in palette, windows, groups order"
            assertTrue (not (entry.Contains next)) "The first card holds more than the palette, window search and group search"
        // The tab menu's and the settings' commands are given keys in the palette, not listed here.
        assertTrue (view.control.Controls.Find("rename-tab",true).Length=0 && view.control.Controls.Find("toggle-dim-inactive-groups",true).Length=0)
                   "The Shortcuts page lists commands the palette is for"
        // Nor is a key given to one there: the palette shows it beside the command's name.
        hotKeys.["rename-tab"] <- SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F7)
        do
            let given = HotKeyView() :> ISettingsView
            assertTrue (given.control.Controls.Find("rename-tab",true).Length=0) "A key given in the palette is listed on the Shortcuts page"
            given.control.Dispose()
        hotKeys.Remove "rename-tab" |> ignore
        // #82: every shortcut with a key to begin with is on the page; one without, such as the
        // split view's or the workspaces', is given its key in the palette.
        for item in SettingsCatalog.all do
            match item.binding with
            | Shortcut _ when not (SettingsCatalog.inSettingsWindow item) ->
                assertTrue (view.control.Controls.Find(item.id,true).Length=0) (sprintf "The Shortcuts page lists %s, which the palette is for" item.id)
            | Shortcut _ ->
                assertTrue (view.control.Controls.Find(item.id,true) |> Array.exists(fun control -> control :? SettingsShortcutInput))
                      (sprintf "The shortcut %s has no editor on the Shortcuts page" item.id)
            | _ -> ()
        let previous = view.control.Controls.Find("previous-tab",true).[0] :?> SettingsShortcutInput
        // Shortcut boxes start from the other editors' width and grow only for longer shortcuts.
        do
            let rec all (control:Control) = seq { yield control; for child in control.Controls do yield! all child }
            let boxes = all view.control |> Seq.choose(function :? SettingsShortcutInput as box -> Some box | _ -> None) |> List.ofSeq
            // The three focus rows reserve equal space for the longest default and its ×.
            let focusKeys = ["focus-mode";"peek-focus";"add-to-focus"]
            let expectedWidth (box:SettingsShortcutInput) =
                let promptWidth text =
                    let size = TextRenderer.MeasureText(tr text,box.Font,Size.Empty,TextFormatFlags.NoPadding)
                    size.Width+2*Dpi.scale 12
                let required key =
                    let caps = SettingsShortcut.parts (SettingsCatalog.shortcutDefault key) |> List.sumBy(fun label ->
                        let text = TextRenderer.MeasureText(label,box.Font,Size.Empty,TextFormatFlags.NoPadding)
                        max (box.Height-Dpi.scale 14) (text.Width+Dpi.scale 8)+Dpi.scale 2)
                    Dpi.scale 8+caps+Dpi.scale 18+Dpi.scale 3
                let focus = if List.contains box.Name focusKeys then List.map required focusKeys |> List.max else 0
                List.max [Dpi.scale SettingsShapes.editorWidth; promptWidth Strings.Shortcuts.pressShortcut; promptWidth Strings.Shortcuts.notSet; focus]
            assertTrue (not boxes.IsEmpty && boxes |> List.forall(fun box -> box.Width=expectedWidth box))
                       (sprintf "Shortcut boxes are not editor width: %A" (boxes |> List.map(fun box -> box.Width)))
            use image = new Bitmap(form.Width,form.Height)
            form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "shortcuts-%A.png" mode))
            // Symbol keys sit in the middle of their caps; a sheet of them to look at.
            use symbols = new Bitmap(Dpi.scale 160,Dpi.scale 40*8)
            for row,key in List.indexed [0xDD;0xDB;0xDC;0xBF;0xBA;0xDE;0xBC;0xBE] do
                use box = new SettingsShortcutInput(Font=next.Font,Height=next.Height,BackColor=next.BackColor)
                box.Shortcut <- (2 <<< 8) ||| key
                box.DrawToBitmap(symbols,Rectangle(0,row*Dpi.scale 40,box.Width,box.Height))
            symbols.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "shortcut-symbols-%A.png" mode))
        let leaderToggle = view.control.Controls.Find("enable-number-leader",true).[0] :?> SettingsToggle
        let leaderKeys = view.control.Controls.Find("leader-keys",true).[0] :?> SettingsTextInput
        let keysText = leaderKeys.Controls.[0] :?> TextBox
        leaderToggle.Checked <- true
        if Localization.current()="en" then
            let original = form.ClientSize
            form.ClientSize <- Size(Dpi.scale 750,original.Height)
            Application.DoEvents()
            for id in ["leader-keys";"pause-in-full-screen"] do
                let row = view.control.Controls.Find(id,true).[0].Parent :?> SettingsRow
                let labels = row.GetControlFromPosition(0,0) :?> TableLayoutPanel
                let note = labels.GetControlFromPosition(0,1)
                assertTrue (note.Visible && note.Height<note.Font.Height*3/2) (sprintf "%s description wraps: %s" id note.Text)
            form.ClientSize <- original
        for index,(keys,_) in List.indexed SettingsCatalog.leaderKeyPresets do
            let preset = view.control.Controls.Find(sprintf "leader-keys-preset-%d" index,true).[0] :?> Button
            preset.PerformClick()
            assertTrue (keysText.Text=keys && settings.getValue("numberLeaderKeys")=box keys) "Selection-key preset did not fill and save immediately"
        keysText.Text <- "asdfghjkl;"
        assertTrue (settings.getValue("numberLeaderKeys")=box "ASDFGHJKL;") "Valid selection keys require Enter or editor blur to save"
        key keysText Keys.Enter
        assertTrue (settings.getValue("numberLeaderKeys")=box "ASDFGHJKL;" && keysText.Text="ASDFGHJKL;") "Custom selection keys were not saved in order"
        keysText.Text <- "AA"
        assertTrue (keysText.AccessibleDescription=tr Strings.Settings.invalidLeaderKeys && settings.getValue("numberLeaderKeys")=box "ASDFGHJKL;") "Repeated selection keys were accepted or not explained"
        key keysText Keys.Escape
        keysText.Text <- "AA"
        keysText.Focus() |> ignore
        key keysText Keys.Enter
        Application.DoEvents()
        key keysText Keys.Escape
        keysText.Text <- "qwerty"
        assertTrue (settings.getValue("numberLeaderKeys")=box "QWERTY") "Replacing selection keys was not saved immediately"
        keysText.Text <- "qwertyy"
        assertTrue (settings.getValue("numberLeaderKeys")=box "QWERTY") "An invalid edit replaced the last valid saved selection keys"
        key keysText Keys.Escape
        leaderToggle.Checked <- false
        assertTrue ((leaderKeys.Parent :?> SettingsRow).Collapsed) "Selection keys remain visible while the leader is disabled"
        // One drop-down switches tabs by number: off, Ctrl + 1–9 or Alt + 1–9.
        let numeric = view.control.Controls.Find("switch-tabs-by-number",true).[0] :?> SettingsCombo
        let numericChoice = view.control.Controls.Find("number-shortcut",true).[0] :?> SettingsCombo
        assertTrue (view.control.Controls.Find("number-shortcut-apps",true).Length=0 && SettingsCatalog.all |> List.forall(fun item -> item.id<>"number-shortcut-apps")) "App shortcut mode remains on the settings page or in search"
        let numericRow = numericChoice.Parent :?> SettingsRow
        numeric.SelectedIndex <- 0
        assertTrue (numericRow.Collapsed && not (settings.getValue("enableCtrlNumberHotKey") :?> bool)) "Off did not turn switching by number off"
        numeric.SelectedIndex <- 2
        assertTrue (numericRow.Collapsed && (settings.getValue("enableCtrlNumberHotKey") :?> bool) && settings.getValue("numberHotKeyModifier") :?> string = "Alt")
                   "Alt + 1–9 was not saved, or the key still has a row of its own"
        // Off, an app switched on from the tab menu still uses a key, chosen on its own row.
        settingValues.["enabledNumberShortcutPaths"] <- box(Set2(List2([@"C:\Apps\Editor.exe"])))
        numeric.SelectedIndex <- 0
        assertTrue (not numericRow.Collapsed) "The key was hidden while an app still switches tabs by number"
        settingValues.["enabledNumberShortcutPaths"] <- box(Set2<string>())
        numeric.SelectedIndex <- 2
        let numericPlugin = NumericTabHotKeyPlugin()
        let target ctrl alt = numericPlugin.targetIndex(WindowMessages.WM_KEYDOWN,0x31,ctrl,altPressed=alt)
        assertTrue (target false true=Some 0 && target true false=None && target true true=None) "Alt mode captures another modifier combination"
        numeric.SelectedIndex <- 1
        assertTrue (target true false=Some 0 && target false true=None && target true true=None) "Ctrl mode captures another modifier combination"
        match (SettingsCatalog.find "number-shortcut").binding with
        | Choice(_,values,_) -> assertTrue (values=["Ctrl";"Alt"]) "Modifier picker offers more than Ctrl and Alt"
        | _ -> failwith "Number modifier is not a choice"
        next.StartRecording()
        assertTrue (command next Keys.A && next.IsRecording && next.Shortcut=3623) "Plain key is refused while recording"
        assertTrue (ShortcutRecording.isActive()) "Recording did not set the app's own keys aside"
        command next Keys.Escape |> ignore
        assertTrue (not next.IsRecording && next.Shortcut=3623) "Esc cancels recording"
        assertTrue (not (ShortcutRecording.isActive())) "Cancelling a recording did not give the keys back"
        // Another app's registered chord bypasses ProcessCmdKey. The recording hook must explain
        // it, preserve the old shortcut, and leave the box listening for a different key.
        next.StartRecording()
        let captureField = typeof<SettingsShortcutInput>.GetFields(BindingFlags.Instance ||| BindingFlags.NonPublic) |> Array.find(fun field -> field.FieldType=typeof<ShortcutConflictCapture option>)
        let capture = (captureField.GetValue(next) :?> ShortcutConflictCapture option).Value
        use competitor = new Control()
        let reserve keys =
            let chord = Bemo.Win32.HotKeyShortcut(HotKeyControlCode=int16(SettingsShortcut.encode keys))
            WinUserApi.RegisterHotKey(competitor.Handle,73,chord.RegisterHotKeyModifierFlags,chord.RegisterHotKeyVirtualKeyCode)
        let blockedKeys =
            [Keys.G;Keys.F9;Keys.F10;Keys.F11;Keys.F14]
            |> List.map(fun key -> Keys.Control ||| Keys.Alt ||| Keys.Shift ||| key)
            |> List.find reserve
        try
            let wasDown = KeyGestureRouting.wasDown
            try
                KeyGestureRouting.wasDown <- fun key _ -> key=int (blockedKeys &&& Keys.KeyCode)
                assertTrue (not (capture.Handle(WindowMessages.WM_SYSKEYDOWN,blockedKeys)))
                           "The conflict hook took a key pressed before recording"
            finally KeyGestureRouting.wasDown <- wasDown
            assertTrue (not (capture.Handle(WindowMessages.WM_SYSKEYDOWN,blockedKeys)) &&
                        not (capture.Handle(WindowMessages.WM_SYSKEYUP,blockedKeys)))
                       "The conflict hook stole a passed key's repeat or release"
            KeyboardHooks.synchronize(fun () ->
                assertTrue (capture.Handle(WindowMessages.WM_SYSKEYDOWN,blockedKeys)) "A competing registered hotkey escaped the recorder")
            assertTrue next.Message.IsNone "The keyboard thread changed the editor directly"
            Application.DoEvents()
            assertTrue (next.IsRecording && next.Shortcut=3623 && next.LastPressed=SettingsShortcut.encode blockedKeys
                        && next.Message=Some(tr Strings.Shortcuts.inUseByAnotherApp)) "An occupied hotkey did not explain the refusal while preserving the old key"
            assertTrue (not (capture.Handle(WindowMessages.WM_SYSKEYUP,blockedKeys,flags=LlKeyboardHookFlags.LLKHF_INJECTED)) &&
                        capture.Handle(WindowMessages.WM_SYSKEYUP,blockedKeys)) "A simulated release ended a physical conflict"
        finally WinUserApi.UnregisterHotKey(competitor.Handle,73) |> ignore
        KeyboardHooks.synchronize(fun () ->
            assertTrue (not (capture.Handle(WindowMessages.WM_SYSKEYDOWN,blockedKeys)) &&
                        not (capture.Handle(WindowMessages.WM_SYSKEYUP,blockedKeys))) "A free key was swallowed by the conflict hook")
        assertTrue (reserve blockedKeys) "The conflict probe leaked its temporary registration"
        try
            KeyboardHooks.synchronize(fun () ->
                assertTrue (capture.Handle(WindowMessages.WM_SYSKEYDOWN,blockedKeys) &&
                            capture.Handle(WindowMessages.WM_SYSKEYUP,blockedKeys)) "The recorder lost the next conflict")
            command next Keys.Escape |> ignore
            next.StartRecording()
            Application.DoEvents()
            assertTrue (next.IsRecording && next.Message.IsNone) "An old conflict reached the next recording"
        finally WinUserApi.UnregisterHotKey(competitor.Handle,73) |> ignore
        command next blockedKeys |> ignore
        assertTrue (not next.IsRecording && next.Message.IsNone) "A successful recording retained the previous conflict notice"
        next.Shortcut <- 3623
        hotKeys.["nextTab"] <- 3623
        assertTrue (not (capture.Handle(WindowMessages.WM_SYSKEYDOWN,blockedKeys))) "A stopped recording still captured keys"
        next.StartRecording()
        command next (Keys.Control ||| Keys.OemCloseBrackets) |> ignore
        let expected = SettingsShortcut.encode (Keys.Control ||| Keys.OemCloseBrackets)
        assertTrue (not next.IsRecording && next.Shortcut=expected && hotKeys.["nextTab"]=expected) "Recorded shortcut saved"
        assertTrue (not next.IsHighlighted) "Recorded shortcut kept the listening highlight"
        next.StartRecording()
        assertTrue next.IsHighlighted "Recording must be highlighted"
        command next (Keys.Control ||| Keys.OemCloseBrackets) |> ignore
        assertTrue (not next.IsRecording && next.Message.IsSome && not next.IsHighlighted && hotKeys.["nextTab"]=expected) "Same shortcut must say it is already set"
        command next Keys.Enter |> ignore
        assertTrue (next.IsRecording && next.IsHighlighted) "Enter must restart recording"
        command next Keys.Escape |> ignore
        assertTrue (not next.IsHighlighted) "Cancelled recording kept the listening highlight"
        // A key another action has moves to this one, which says where it came from; the other's box
        // shows it has none. Then both go back as they were.
        previous.StartRecording()
        command previous (Keys.Control ||| Keys.OemCloseBrackets) |> ignore
        assertTrue (previous.Shortcut=expected && hotKeys.["prevTab"]=expected && hotKeys.["nextTab"]=0 && next.Shortcut=0)
                   "A key another action has did not move to the one it was pressed for"
        assertTrue (previous.Message=Some(tr (Strings.Shortcuts.takenFrom (tr Strings.Settings.nextTab.caption))) && not previous.MessageIsError)
                   (sprintf "Taking another action's key said %A" previous.Message)
        hotKeys.["prevTab"] <- 3621
        previous.Shortcut <- 3621
        hotKeys.["nextTab"] <- expected
        next.Shortcut <- expected
        previous.StartRecording()
        command previous (Keys.Control ||| Keys.B) |> ignore
        assertTrue (previous.Shortcut=3621 && hotKeys.["prevTab"]=3621) "Unavailable shortcut restored"
        previous.StartRecording()
        command previous Keys.Back |> ignore
        assertTrue (previous.Shortcut=0 && hotKeys.["prevTab"]=0 && not previous.IsRecording) "Backspace removes the shortcut"
        // Enter with nothing held while recording removes it too.
        previous.Shortcut <- 3621
        hotKeys.["prevTab"] <- 3621
        previous.StartRecording()
        command previous Keys.Enter |> ignore
        assertTrue (previous.Shortcut=0 && hotKeys.["prevTab"]=0 && not previous.IsRecording) "Enter with nothing held did not remove the shortcut"
        // Alt+Enter, which the palette keeps for setting a shortcut, is refused by name, the shortcut
        // left as it was.
        previous.Shortcut <- 3621
        hotKeys.["prevTab"] <- 3621
        for reserved,why in [Keys.Alt ||| Keys.Enter,Strings.Shortcuts.usedByPalette] do
            previous.StartRecording()
            command previous reserved |> ignore
            assertTrue (previous.Shortcut=3621 && hotKeys.["prevTab"]=3621 && previous.Message=Some(tr why))
                       (sprintf "%A was taken as a shortcut" reserved)
            // Said with the key on a line under the box, as the palette says it, not cut short in it.
            let row = previous.Parent :?> TableLayoutPanel
            let said = tr (Strings.Shortcuts.keySays (SettingsShortcut.text (SettingsShortcut.encode reserved)) (tr why))
            match row.GetControlFromPosition(1,1) with
            | :? Label as note -> assertTrue (not previous.ShowsMessage && note.Visible && note.Text=said) (sprintf "The refusal of %A under the box reads %A" reserved note.Text)
            | _ -> failwithf "The refusal of %A is not on a line under the box" reserved
            command previous Keys.Escape |> ignore
        // A key of the lists, used only in the palette and the window search, may be Tab too; keys
        // that type into the box may not, nor Tab for the whole desktop.
        for keyData,inList,desktop in [Keys.Tab,true,false; Keys.Shift ||| Keys.Tab,true,false; Keys.Control ||| Keys.Tab,true,true
                                       Keys.F6,true,true; Keys.A,false,false; Keys.Space,false,false; Keys.Enter,false,false; Keys.Shift ||| Keys.A,false,false] do
            assertTrue (SettingsShortcut.isAcceptableInList keyData=inList && SettingsShortcut.isAcceptable keyData=desktop)
                       (sprintf "%A is wrongly allowed or refused as a key" keyData)
        // Keys Windows uses are the user's to take: Alt+Space, the window menu's key, which
        // launchers commonly take, and Alt+F4 or Ctrl+Esc, which the editor no longer refuses itself.
        for windowsKey in [Keys.Alt ||| Keys.Space;Keys.Alt ||| Keys.F4;Keys.Control ||| Keys.Escape] do
            previous.Shortcut <- 3621
            previous.StartRecording()
            command previous windowsKey |> ignore
            assertTrue (previous.Shortcut=SettingsShortcut.encode windowsKey && not (SettingsShortcut.isReserved windowsKey))
                       (sprintf "%A was refused as a shortcut" windowsKey)
        previous.Shortcut <- 3621
        previous.Clear()
        assertTrue (hotKeys.["prevTab"]=0) "Clear removes the shortcut"
        // Swapped and cleared shortcuts both come back to the catalog defaults.
        hotKeys.["nextTab"] <- 3621
        next.Shortcut <- 3621
        let search = view.control.Controls.Find("search-tabs",true).[0] :?> SettingsShortcutInput
        assertTrue (search.Shortcut=0) "Explicitly cleared tab search shortcut was not preserved"
        hotKeys.["searchTabs"] <- 1568
        search.Shortcut <- 1568
        // A key given in the palette to a command the page does not list goes back to none as well.
        hotKeys.["rename-tab"] <- SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F7)
        let dark = ChoiceShortcut.key "theme" "dark"
        hotKeys.[dark] <- SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F6)
        // So does a key given to a window in the window search, or to a group in Switch groups.
        windowKeys.Value <- [{ path= @"C:\Apps\Notes.exe"; title="Notes"; code=SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F8) }]
        groupKeys.Value <- [{ ruleGroupId=""; groupToken=42; paths=[@"C:\Apps\Notes.exe"]; titles=["Notes"]; label="Notes"; code=SettingsShortcut.encode (Keys.Control ||| Keys.Alt ||| Keys.F9) }]
        assertTrue (restoreButton.AccessibleDescription=tr Strings.Shortcuts.restoreDefaultsHelp) "The reset button does not say what it resets"
        restoreButton.PerformClick()
        assertTrue windowKeys.Value.IsEmpty "Restore default shortcuts left a key given to a window"
        assertTrue groupKeys.Value.IsEmpty "Restore default shortcuts left a key given to a group"
        assertTrue (hotKeys.["nextTab"]=3623 && hotKeys.["prevTab"]=3621 && next.Shortcut=3623 && previous.Shortcut=3621) "Restore default shortcuts"
        assertTrue (hotKeys.[dark]=0) "Restore default shortcuts left a key on a fixed option"
        assertTrue (hotKeys.["rename-tab"]=0) "Restore default shortcuts left a key given in the palette"
        assertTrue (hotKeys.["searchTabs"]=1620 && search.Shortcut=1620) "Restore default must set tab search to Ctrl+Alt+T"
        let switchGroups = view.control.Controls.Find("switch-groups",true).[0] :?> SettingsShortcutInput
        assertTrue (hotKeys.["switchGroups"]=1607 && switchGroups.Shortcut=1607) "Restore default must set group search to Ctrl+Alt+G"
        Application.DoEvents()
        let focusBoxes =
            [ for key in ["focus-mode";"peek-focus";"add-to-focus"] do
                  let input = view.control.Controls.Find(key,true) |> Array.exactlyOne :?> SettingsShortcutInput
                  let expected = SettingsCatalog.shortcutDefault key
                  assertTrue (expected<>0 && hotKeys.[key]=expected && input.Shortcut=expected) ("Missing focus shortcut after reset: "+key)
                  yield input ]
        let focusCard = focusBoxes.Head.Parent.Parent
        let edges = focusBoxes |> List.map(fun input -> input.Parent.Left+input.Left,input.Parent.Left+input.Right)
        assertTrue (List.distinct edges |> List.length=1 && fst edges.Head>=0 && snd edges.Head<=focusCard.ClientSize.Width)
            (sprintf "Focus shortcut boxes misaligned or clipped: %A in %A" edges focusCard.ClientSize)
        use focusImage = new Bitmap(focusCard.Width,focusCard.Height)
        focusCard.DrawToBitmap(focusImage,Rectangle(Point.Empty,focusImage.Size))
        focusImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "focus-shortcuts-%A.png" mode))
        let newTab = view.control.Controls.Find("new-tab",true).[0] :?> SettingsShortcutInput
        assertTrue (hotKeys.["newTab"]=1614 && newTab.Shortcut=1614) "Restore default must set new tab to Ctrl+Alt+N"
        hotKeys.["prevTab"] <- 3621
        Application.DoEvents()
        paints form "The shortcuts page"
        // A setting found by search blinks: its row's labels go to the tint, back, and to it again.
        if mode=DarkTheme then
            let rec labelOf (control:Control) =
                if control :? Label && control.Text=(tr Strings.Settings.previousTab.caption) then Some control
                else control.Controls |> Seq.cast<Control> |> Seq.tryPick labelOf
            let label = (labelOf view.control).Value
            let resting = label.BackColor
            SettingsUi.flash previous
            let clock = Diagnostics.Stopwatch.StartNew()
            let samples = ResizeArray<bool>()
            while clock.ElapsedMilliseconds<1800L do
                Application.DoEvents()
                samples.Add(label.BackColor<>resting)
                Threading.Thread.Sleep(10)
            let changes = samples |> Seq.pairwise |> Seq.filter(fun (a,b) -> a<>b) |> Seq.length
            printfn "Flash: %d samples, %d changes, tinted %d" samples.Count changes (samples |> Seq.filter id |> Seq.length)
            assertTrue (changes>=4 && not samples.[samples.Count-1]) (sprintf "A found setting did not blink twice and clear: %d changes" changes)
        hotKeys.["nextTab"] <- 3623
        form.Close()
    // Palette rows: a shortcut just after the name, a value with its drop-down arrow, a switch.
    do
        use rowsForm = new Form(ClientSize=Size(560,200),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false)
        let rows = new SettingsTreeList([TreeListColumn("",0,TextColumn);TreeListColumn("",160,TextColumn,RightAligned=true)],
                                        ShowHeader=false,ShowExpanders=false,RowHeight=36,Dock=DockStyle.Fill,Font=SettingsUi.bodyFont())
        let renamed = TreeListItem("Rename tab",Values=[|"";""|],Suffix="Ctrl+Alt+R")
        let session = TreeListItem("Restore the last session after sign-in",Values=[|"";"Windows only"|],Dropdown=true)
        let lamp = TreeListItem("Dim tabs in inactive groups",Values=[|"";""|],Switch=Some true,Suffix="Ctrl+Alt+D")
        let textColor = TreeListItem("Tab text",Values=[|"";"#FFFFFF"|],ValueSwatch=Some Color.White)
        rows.Roots.AddRange([renamed;session;lamp;textColor])
        rows.Rebuild()
        // Chosen: a row with a shortcut, which lightens on the highlight.
        rows.SelectedItem <- lamp
        rowsForm.Controls.Add(rows)
        SettingsUi.apply rowsForm
        rowsForm.Show()
        Application.DoEvents()
        use image = new Bitmap(rowsForm.ClientSize.Width,rowsForm.ClientSize.Height)
        rows.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","palette-rows.png"))
        rowsForm.Close()
    // A name with a match lit up starts where it does without one, and the text after the match
    // ends where it did: typing must not move it.
    do
        use rowsForm = new Form(ClientSize=Size(400,240),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false)
        let rows = new SettingsTreeList([TreeListColumn("",0,TextColumn)],ShowHeader=false,ShowExpanders=false,RowHeight=36,Dock=DockStyle.Fill,Font=SettingsUi.bodyFont())
        let plain = TreeListItem("Rename tab")
        let lit = TreeListItem("Rename tab",Highlights=[|[0,2]|])
        // One letter inside a word, where the cut loses the pair's kerning.
        let whole = TreeListItem("Reset to defaults")
        let cut = TreeListItem("Reset to defaults",Highlights=[|[12,1]|])
        rows.Roots.AddRange([plain;lit;whole;cut])
        rows.Rebuild()
        rowsForm.Controls.Add(rows)
        SettingsUi.apply rowsForm
        rowsForm.Show()
        Application.DoEvents()
        use image = new Bitmap(rowsForm.ClientSize.Width,rowsForm.ClientSize.Height)
        rows.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        let background = image.GetPixel(image.Width-2,10).ToArgb()
        let firstInk (item:TreeListItem) =
            seq { for x in 0..image.Width/2 do
                    for y in (let row = rows.RowBounds(item).Value in [row.Top+2..row.Bottom-3]) do
                        if image.GetPixel(x,y).ToArgb()<>background then yield x }
            |> Seq.tryHead |> Option.defaultValue -1
        let lastInk (item:TreeListItem) =
            seq { for x in image.Width/2 .. -1 .. 0 do
                    for y in (let row = rows.RowBounds(item).Value in [row.Top+2..row.Bottom-3]) do
                        if image.GetPixel(x,y).ToArgb()<>background then yield x }
            |> Seq.tryHead |> Option.defaultValue -1
        let plainLeft,litLeft = firstInk plain,firstInk lit
        assertTrue (plainLeft>0 && abs(plainLeft-litLeft)<=1) (sprintf "A lit match moved its name: %d against %d" litLeft plainLeft)
        let wholeRight,cutRight = lastInk whole,lastInk cut
        assertTrue (wholeRight>0 && wholeRight=cutRight) (sprintf "A lit letter moved the text after it: it ends at %d, not %d" cutRight wholeRight)
        rowsForm.Close()
    // A row that does nothing now is all in the disabled grey, its match too, as a menu's disabled
    // item: in the secondary grey it stood nearly as bright as the rows that can act.
    if not SystemInformation.HighContrast then
        use rowsForm = new Form(ClientSize=Size(400,120),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false)
        let rows = new SettingsTreeList([TreeListColumn("",0,TextColumn)],ShowHeader=false,ShowExpanders=false,RowHeight=36,Dock=DockStyle.Fill,Font=SettingsUi.bodyFont())
        let live = TreeListItem("Focus the next pane",Highlights=[|[10,4]|])
        let dimmed = TreeListItem("Focus the next pane",Highlights=[|[10,4]|],Dimmed=true)
        rows.Roots.AddRange([live;dimmed])
        rows.Rebuild()
        rowsForm.Controls.Add(rows)
        SettingsUi.apply rowsForm
        rowsForm.Show()
        Application.DoEvents()
        use image = new Bitmap(rowsForm.ClientSize.Width,rowsForm.ClientSize.Height)
        rows.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        let p = SettingsColors.current()
        let background = image.GetPixel(image.Width-2,10)
        let distance (a:Color) (b:Color) = abs(int a.R-int b.R)+abs(int a.G-int b.G)+abs(int a.B-int b.B)
        /// The pixel furthest from the background in a stretch of the row: the ink at its fullest.
        let strongest (item:TreeListItem) fromX toX =
            let row = rows.RowBounds(item).Value
            [for y in row.Top+2..row.Bottom-3 do for x in fromX..toX -> image.GetPixel(x,y)] |> List.maxBy (distance background)
        let lead (item:TreeListItem) = strongest item 0 (TextRenderer.MeasureText("Focus the",rows.Font).Width)
        let text = lead dimmed
        assertTrue (distance text p.disabledText<40) (sprintf "A dimmed row's text is %A, not the disabled grey %A" text p.disabledText)
        assertTrue (distance (lead live) background>distance text background*2) "A dimmed row reads as strongly as a row that can act"
        let matchFrom = TextRenderer.MeasureText("Focus the ",rows.Font).Width
        let matchTo = TextRenderer.MeasureText("Focus the next",rows.Font).Width
        let liveMark,dimMark = strongest live matchFrom matchTo,strongest dimmed matchFrom matchTo
        assertTrue (distance dimMark p.disabledText<40 && distance liveMark p.disabledText>=40) (sprintf "A dimmed row's match is %A, not the disabled grey %A as the rest of it (a live row's is %A)" dimMark p.disabledText liveMark)
        rowsForm.Close()
    // The palette's search box: no outline round it, only a line along its foot.
    do
        use boxForm = new Form(ClientSize=Size(300,60),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false)
        boxForm.BackColor <- (SettingsColors.current()).surface
        let box = new SettingsSearchBox(new TextBox(BorderStyle=BorderStyle.None),Dock=DockStyle.Fill,Underlined=true)
        boxForm.Controls.Add(box)
        boxForm.Show()
        Application.DoEvents()
        use image = new Bitmap(box.Width,box.Height)
        box.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        let background = boxForm.BackColor.ToArgb()
        let middle = image.Width*3/4
        assertTrue (image.GetPixel(middle,1).ToArgb()=background && image.GetPixel(1,image.Height/2).ToArgb()=background)
                   "The palette's search box still has an outline"
        assertTrue (image.GetPixel(middle,image.Height-1).ToArgb()<>background) "The palette's search box has no line under it"
        boxForm.Close()
    // At a row's right end, a note ends where a switch does, and a value sits close to its arrow.
    do
        use rowsForm = new Form(ClientSize=Size(420,200),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false)
        let rows = new SettingsTreeList([TreeListColumn("",0,TextColumn);TreeListColumn("",160,TextColumn,RightAligned=true)],
                                        ShowHeader=false,ShowExpanders=false,RowHeight=36,Dock=DockStyle.Fill,Font=SettingsUi.bodyFont())
        let note = TreeListItem("Location",Values=[|"";"Support"|])
        let switch = TreeListItem("Tabs",Values=[|"";""|],Switch=Some true)
        let value = TreeListItem("Leader",Values=[|"";"Ctrl"|],Dropdown=true)
        rows.Roots.AddRange([note;switch;value])
        rows.Rebuild()
        rowsForm.Controls.Add(rows)
        SettingsUi.apply rowsForm
        rowsForm.Show()
        Application.DoEvents()
        use image = new Bitmap(rows.Width,rows.Height)
        rows.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        let background = image.GetPixel(image.Width/2,(rows.RowBounds(note).Value.Top+rows.RowBounds(note).Value.Bottom)/2).ToArgb()
        // The columns at the right half of a row with anything drawn in them.
        let inked (item:TreeListItem) =
            let row = rows.RowBounds(item).Value
            [ for x in image.Width/2..image.Width-1 do
                if [row.Top+2..row.Bottom-3] |> List.exists(fun y -> image.GetPixel(x,y).ToArgb()<>background) then yield x ]
        let noteEnd,switchEnd = List.max (inked note),List.max (inked switch)
        assertTrue (abs(noteEnd-switchEnd)<=Dpi.scale 2) (sprintf "A note at the right ends at %d, a switch at %d" noteEnd switchEnd)
        // The arrow is the last run of ink; the value's text ends before the gap ahead of it.
        let columns = inked value |> List.rev
        let arrowStart = columns |> List.pairwise |> List.tryFind(fun (later,earlier) -> later-earlier>1) |> Option.map fst
        let textEnd = columns |> List.pairwise |> List.tryFind(fun (later,earlier) -> later-earlier>1) |> Option.map snd
        match arrowStart,textEnd with
        | Some arrow,Some text -> assertTrue (arrow-text<=Dpi.scale 9) (sprintf "A value sits %d px from its arrow" (arrow-text))
        | _ -> assertTrue false "A value and its arrow could not be told apart"
        rowsForm.Close()
    // An overlaid action column takes no room: the columns before it reach the row's right end,
    // its buttons standing over that end, the text fading out before them.
    do
        let columns overlay =
            [TreeListColumn("Name",120,TextColumn);TreeListColumn("Title",0,TextColumn);TreeListColumn("Method",130,TextColumn)
             TreeListColumn("",60,ActionColumn,Overlay=overlay)]
        use reserved = new SettingsTreeList(columns false,Size=Size(600,200),Font=SettingsUi.bodyFont())
        use overlaid = new SettingsTreeList(columns true,Size=Size(600,200),Font=SettingsUi.bodyFont())
        let spans (list:SettingsTreeList) = list.ColumnSpans
        let methodEnd (list:SettingsTreeList) = let x,w = (spans list).[2] in x+w
        assertTrue (snd (spans overlaid).[3]=0 && methodEnd overlaid=methodEnd reserved+Dpi.scale 60)
                   (sprintf "An overlaid action column kept room of its own: %A %A" (spans overlaid) (spans reserved))
        overlaid.RowActions <- [EditGlyph;DeleteGlyph]
        overlaid.CellGap <- 8
        let row = TreeListItem("notepad.exe",Values=[|"";"A title long enough to run under the row's buttons";"Exact match"|],AlwaysShowActions=true)
        overlaid.Roots.Add(row)
        overlaid.Rebuild()
        use shot = new Bitmap(overlaid.Width,overlaid.Height)
        overlaid.DrawToBitmap(shot,Rectangle(Point.Empty,overlaid.Size))
        shot.Save(IO.Path.Combine(__SOURCE_DIRECTORY__,"Debug","tree-overlay-actions.png"))
        // The scroll bar coming in moves no column: its thin room is kept all along.
        let before = overlaid.ColumnSpans
        for i in 1..30 do overlaid.Roots.Add(TreeListItem(sprintf "row %d" i,Values=[|"";"";""|]))
        overlaid.Rebuild()
        overlaid.PerformLayout()
        assertTrue (overlaid.ColumnSpans=before) (sprintf "The columns moved as the scroll bar came in: %A %A" before overlaid.ColumnSpans)
    // SettingsTreeList: expansion, keyboard navigation, check boxes and selection events.
    let treeList = new SettingsTreeList([TreeListColumn("Name",0,TextColumn);TreeListColumn("On",80,CheckColumn)])
    treeList.Size <- Size(400,300)
    let parentItem = TreeListItem("parent",Checks=[|None;Some false|])
    let childItem = parentItem.Add(TreeListItem("child"))
    let secondItem = TreeListItem("second")
    treeList.Roots.AddRange([parentItem;secondItem])
    treeList.Rebuild()
    let mutable toggled = None
    let mutable selections = 0
    treeList.CheckChanged.Add(fun (item,column,value) -> toggled <- Some(item.Text,column,value))
    treeList.SelectionChanged.Add(fun _ -> selections <- selections+1)
    key treeList Keys.Down
    assertTrue (Object.ReferenceEquals(treeList.SelectedItem,parentItem) && selections=1) "Tree list: first row selected"
    key treeList Keys.Down
    assertTrue (Object.ReferenceEquals(treeList.SelectedItem,secondItem)) "Tree list: collapsed children are skipped"
    key treeList Keys.Up
    key treeList Keys.Right
    assertTrue parentItem.Expanded "Tree list: Right expands"
    key treeList Keys.Down
    assertTrue (Object.ReferenceEquals(treeList.SelectedItem,childItem)) "Tree list: expanded children are listed"
    key treeList Keys.Left
    assertTrue (Object.ReferenceEquals(treeList.SelectedItem,parentItem)) "Tree list: Left moves to the parent"
    key treeList Keys.Space
    assertTrue (toggled=Some("parent",1,true) && parentItem.Checks.[1]=Some true) "Tree list: Space toggles the check box"
    parentItem.CheckEnabled <- [|true;false|]
    toggled <- None
    key treeList Keys.Space
    assertTrue (toggled=None && parentItem.Checks.[1]=Some true) "Tree list: a disabled check box cannot be toggled"
    parentItem.CheckEnabled <- [||]
    key treeList Keys.Left
    assertTrue (not parentItem.Expanded) "Tree list: Left collapses"
    treeList.Roots.Remove(parentItem) |> ignore
    treeList.Rebuild()
    assertTrue (isNull treeList.SelectedItem) "Tree list: removed selection is cleared"
    treeList.Dispose()
    // Fractional scrolling must never let GDI row text paint over the fixed column header.
    do
        use host = new Form(ClientSize=Size(520,190),ShowInTaskbar=false,Font=SettingsUi.bodyFont())
        use tree = new SettingsTreeList([TreeListColumn("Header",0,TextColumn)])
        tree.Dock <- DockStyle.Fill
        for number in 1..20 do tree.Roots.Add(TreeListItem(sprintf "ROW TEXT OVERLAP %d" number))
        tree.Rebuild()
        host.Controls.Add(tree)
        host.Show()
        Application.DoEvents()
        use before = new Bitmap(tree.Width,tree.Height)
        tree.DrawToBitmap(before,Rectangle(Point.Empty,before.Size))
        typeof<SettingsTreeList>.GetField("offset",BindingFlags.Instance ||| BindingFlags.NonPublic).SetValue(tree,Dpi.scale 18)
        use after = new Bitmap(tree.Width,tree.Height)
        tree.DrawToBitmap(after,Rectangle(Point.Empty,after.Size))
        let mutable changed = 0
        for y in 0..Dpi.scale 30-1 do
            for x in 0..tree.Width-Dpi.scale 24-1 do
                if before.GetPixel(x,y)<>after.GetPixel(x,y) then changed <- changed+1
        assertTrue (changed=0) (sprintf "Scrolled row text changed %d header pixels" changed)
        host.Close()
    // An app's colour: a dot just after its name, the name drawn as before.
    do
        use host = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ClientSize=Size(420,120))
        let list = new SettingsTreeList([TreeListColumn("Name",0,TextColumn)],Dock=DockStyle.Fill)
        host.Controls.Add(list)
        SettingsUi.apply host
        host.Show()
        let dotColor = Color.FromArgb(220,40,40)
        list.Roots.AddRange([TreeListItem("editor.exe",Glyph=WindowGlyph,NameSwatch=Some dotColor);TreeListItem("other.exe",Glyph=WindowGlyph)])
        list.Rebuild()
        use image = new Bitmap(list.Width,list.Height)
        list.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        let near (pixel:Color) = abs(int pixel.R-int dotColor.R)+abs(int pixel.G-int dotColor.G)+abs(int pixel.B-int dotColor.B)<30
        let rowOf y = list.ItemAt(Point(Dpi.scale 20,y)) |> Option.map(fun row -> row.Text)
        let dotted = [ for y in 0..image.Height-1 do for x in 0..image.Width-1 do if near (image.GetPixel(x,y)) then yield x,y ]
        let nameEnd = Dpi.scale 20+TextRenderer.MeasureText("editor.exe",list.Font).Width
        assertTrue (not dotted.IsEmpty && dotted |> List.forall(fun (x,y) -> rowOf y=Some "editor.exe" && x>=nameEnd))
                   "An app's colour is not a dot after its name on its own row"
        host.Close()
    // Row actions: buttons beside the name of the row under the pointer. A press selects the row
    // and acts, and a double-click on one does not also open the row.
    do
        use host = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ClientSize=Size(420,200))
        let list = new SettingsTreeList([TreeListColumn("Name",0,TextColumn);TreeListColumn("Title",120,TextColumn);TreeListColumn("",60,ActionColumn)],Dock=DockStyle.Fill)
        host.Controls.Add(list)
        SettingsUi.apply host
        host.Show()
        let workspace = TreeListItem("Morning",Glyph=WorkspaceGlyph)
        let group = workspace.Add(TreeListItem("Editors",Glyph=GroupGlyph))
        group.Add(TreeListItem("notes.txt",Glyph=WindowGlyph)) |> ignore
        list.Roots.AddRange([workspace;TreeListItem("Evening",Glyph=WorkspaceGlyph)])
        list.RowActions <- [EditGlyph;DeleteGlyph]
        list.ExpandOnDoubleClick <- false
        list.Rebuild()
        let mutable invoked = []
        let mutable activated = 0
        let mutable expandedRows = []
        list.ActionInvoked.Add(fun (item,index) -> invoked <- invoked @ [item.Text,index])
        list.ItemActivated.Add(fun _ -> activated <- activated+1)
        list.ExpandedChanged.Add(fun item -> expandedRows <- expandedRows @ [item.Text,item.Expanded])
        let send name (args:EventArgs) =
            typeof<SettingsTreeList>.GetMethod(name,BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(list,[|box args|]) |> ignore
        let at x y = MouseEventArgs(MouseButtons.Left,1,x,y,0)
        let hoveredAction() = typeof<SettingsTreeList>.GetField("hoveredAction",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(list) :?> int
        // The second row, Evening, under the pointer: find its two buttons by moving along it.
        let y = Dpi.scale 30+Dpi.scale 30+Dpi.scale 15
        let buttons =
            [0..2..list.Width-1] |> List.choose(fun x ->
                send "OnMouseMove" (at x y)
                if hoveredAction()>=0 then Some(hoveredAction(),x) else None)
            |> List.groupBy fst |> List.map(fun (index,xs) -> index,snd (List.head xs))
        assertTrue (List.map fst buttons = [0;1]) (sprintf "The row under the pointer does not show its two actions: %A" buttons)
        let editX = snd buttons.Head
        send "OnMouseDown" (at (snd buttons.[1]) y)
        assertTrue (invoked=["Evening",1] && list.SelectedItem.Text="Evening") "Pressing a row action does not select the row and act"
        send "OnMouseDoubleClick" (at editX y)
        assertTrue (activated=0) "A double-click on a row action also opens the row"
        // The first row's buttons are gone once the pointer leaves it.
        send "OnMouseMove" (at editX (Dpi.scale 30+Dpi.scale 15+Dpi.scale 30*5))
        assertTrue (hoveredAction() = -1) "A row's actions stay after the pointer leaves it"
        list.SetExpanded(workspace,true)
        assertTrue (expandedRows=["Morning",true]) "Expanding a row is not reported"
    do
        use list = new SettingsTreeList([TreeListColumn("App",0,TextColumn);TreeListColumn("Tabs",80,CheckColumn)],Size=Size(Dpi.scale 500,Dpi.scale 160))
        let app = TreeListItem("Steam++.exe",Glyph=WindowGlyph,Suffix=tr Strings.AppRules.differentPermissions,WarningTip=tr Strings.AppRules.permissionHint,Checks=[|None;Some true|])
        let other = TreeListItem("Other")
        list.Roots.AddRange([app;other])
        list.Rebuild()
        let hover row x =
            let bounds = (list.RowBounds row).Value
            let mouse = MouseEventArgs(MouseButtons.None,0,x,bounds.Top+bounds.Height/2,0)
            typeof<SettingsTreeList>.GetMethod("OnMouseMove",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(list,[|box mouse|]) |> ignore
            typeof<SettingsTreeList>.GetField("tooltipText",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(list) :?> string
        let left = list.NameLeft app
        let suffix = left+TextRenderer.MeasureText(app.Text,list.Font).Width+Dpi.scale 12
        for x in [left-Dpi.scale 14;left+Dpi.scale 5;suffix] do
            assertTrue (hover app x=app.WarningTip) "The permission tip missed the icon, name or warning"
            assertTrue (hover other x="") "The permission tip stayed on another app"
        for x in [5;370;460;498] do
            assertTrue (hover app (Dpi.scale x)="") "The permission tip covered empty space or a checkbox"
    // The report view scrolls its full-height text box by pixels from the settings scrollbar.
    do
        use host = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ClientSize=Size(300,200))
        let view = new SettingsTextView(Dock=DockStyle.Fill)
        host.Controls.Add(view)
        host.Show()
        view.TextBox.Text <- String.Join(Environment.NewLine,[1..200] |> List.map string)
        Application.DoEvents()
        let bar = view.Controls |> Seq.cast<Control> |> Seq.pick(function :? SettingsScrollBar as b -> Some b | _ -> None)
        assertTrue bar.Visible "Report scrollbar is hidden for long text"
        assertTrue (view.TextBox.Height > view.ClientSize.Height*5) "Report text box is not as tall as its text"
        key bar Keys.End
        Application.DoEvents()
        assertTrue (view.TextBox.Top < 0 && abs(view.TextBox.Bottom-view.ClientSize.Height) <= 1)
                   (sprintf "Settings scrollbar did not scroll the report to its end (top %d, bottom %d)" view.TextBox.Top view.TextBox.Bottom)
    // A button shows it is held down, by mouse or Space, so a click is seen to land.
    do
        use host = new Form(ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ClientSize=Size(200,80))
        let button = SettingsUi.button "Reset"
        host.Controls.Add(button)
        host.Show()
        Application.DoEvents()
        let call name (args:EventArgs) =
            typeof<SettingsActionButton>.GetMethod(name,BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(button,[|box args|]) |> ignore
        let mouse = MouseEventArgs(MouseButtons.Left,1,5,5,0)
        call "OnMouseEnter" EventArgs.Empty
        call "OnMouseDown" mouse
        assertTrue button.IsPressed "A held button does not count as pressed"
        call "OnMouseLeave" EventArgs.Empty
        assertTrue (not button.IsPressed) "A button still looks pressed after the pointer leaves it"
        call "OnMouseUp" mouse
        key button Keys.Space
        assertTrue button.IsPressed "Space does not press a button"
        typeof<SettingsActionButton>.GetMethod("OnKeyUp",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(button,[|box(KeyEventArgs(Keys.Space))|]) |> ignore
        assertTrue (not button.IsPressed) "A button stays pressed after Space is released"
        button.Enabled <- false
        call "OnMouseEnter" EventArgs.Empty
        call "OnMouseDown" mouse
        assertTrue (not button.IsPressed) "A disabled button looks pressed"
    do
        let mode = preferences.mode
        use dialog = new SettingsAlertDialog(AlertKind.Warning,tr Strings.Common.ok,tr Strings.General.exported,false)
        dialog.StartPosition <- FormStartPosition.Manual
        dialog.Location <- Point(-20000,-20000)
        dialog.Show()
        for theme in [LightTheme;DarkTheme;LightTheme] do
            settings.updateAppearance(fun p -> {p with mode=theme})
            Application.DoEvents()
            let p = SettingsColors.current()
            assertTrue (dialog.BackColor=p.background && dialog.ForeColor=p.text) "An open alert did not follow the theme"
            let layout = dialog.Controls |> Seq.cast<Control> |> Seq.pick(function :? TableLayoutPanel as panel -> Some panel | _ -> None)
            let glyph = layout.GetControlFromPosition(0,0)
            use image = new Bitmap(glyph.Width,glyph.Height)
            glyph.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
            assertTrue (image.GetPixel(image.Width/3,image.Height/2).ToArgb()=p.warning.ToArgb()) "The alert did not paint the theme's warning colour"
            if not SystemInformation.HighContrast then
                let amber = Color.FromRGB(if theme=DarkTheme then 0xE8A33D else 0xB06A00)
                assertTrue (p.usedGesture=amber && p.usedGesture<>p.warning) "Used gestures lost their distinct amber colour"
        dialog.Close()
        settings.updateAppearance(fun p -> {p with mode=mode})
    // App rules: a choice made for an app outlasts a change of the default for new apps.
    let filterImplementation = FilterService()
    let filter = filterImplementation :> IFilterService
    // The settings fake lives in this script's static initialiser, which the whole test runs
    // inside: a background thread reading it would wait for the test to end. The App rules page
    // scans on one, so it gets rules of its own below.
    let rules = ref filter
    Services.register<IFilterService>({ new IFilterService with
        member _.isAppWindow hwnd = rules.Value.isAppWindow hwnd
        member _.isAppWindowStyle hwnd = rules.Value.isAppWindowStyle hwnd
        member _.isTabbableWindow hwnd = rules.Value.isTabbableWindow hwnd
        member _.isTabbingEnabledForAllProcessesByDefault with get() = rules.Value.isTabbingEnabledForAllProcessesByDefault and set value = rules.Value.isTabbingEnabledForAllProcessesByDefault <- value
        member _.setIsTabbingEnabledForProcess path enabled = rules.Value.setIsTabbingEnabledForProcess path enabled
        member _.setIsTabbingEnabledForProcesses paths enabled = rules.Value.setIsTabbingEnabledForProcesses paths enabled
        member _.getIsTabbingEnabledForProcess path = rules.Value.getIsTabbingEnabledForProcess path })
    let rule key = settingValues.[key] :?> Set2<string>
    settingValues.["includedPaths"] <- box (Set2(List2(["both.exe"])))
    settingValues.["excludedPaths"] <- box (Set2(List2(["both.exe"])))
    settingValues.["autoGroupingPaths"] <- box (Set2<string>())
    settingValues.["enableTabbingByDefault"] <- box true
    assertTrue (filter.getIsTabbingEnabledForProcess "new.exe") "An app without a rule does not follow the default"
    assertTrue (not (filter.getIsTabbingEnabledForProcess "both.exe")) "An app in both lists does not follow the list of the current default"
    filter.setIsTabbingEnabledForProcesses ["off.exe";"both.exe"] false
    filter.setIsTabbingEnabledForProcess "on.exe" true
    assertTrue (filter.getIsTabbingEnabledForProcess @"D:\Updated\ON.exe") "A tabbing rule did not follow the same exe to a new directory"
    filter.setIsTabbingEnabledForProcess @"D:\Updated\ON.exe" false
    assertTrue (not(filter.getIsTabbingEnabledForProcess "on.exe") && not(filter.getIsTabbingEnabledForProcess @"E:\Portable\on.exe"))
               "Changing one installation left another installation with a different tabbing rule"
    filter.setIsTabbingEnabledForProcess "on.exe" true
    settingValues.["enableTabbingByDefault"] <- box false
    assertTrue (not (filter.getIsTabbingEnabledForProcess "off.exe") && filter.getIsTabbingEnabledForProcess "on.exe")
               "Changing the default for new apps changed apps that were set"
    assertTrue (not (filter.getIsTabbingEnabledForProcess "new.exe") && not (filter.getIsTabbingEnabledForProcess "both.exe"))
               "An app set off, or one without a rule, does not follow its rule and the default"
    filter.setIsTabbingEnabledForProcess "off.exe" true
    assertTrue (filter.getIsTabbingEnabledForProcess "off.exe" && not ((rule "excludedPaths").contains "off.exe")) "Turning an app back on left it in the off list"
    settingValues.["enableTabbingByDefault"] <- box true
    filterImplementation.rememberApplications ["seen-default-on.exe"]
    filter.isTabbingEnabledForAllProcessesByDefault <- false
    assertTrue (filter.getIsTabbingEnabledForProcess "seen-default-on.exe" && not(filter.getIsTabbingEnabledForProcess "unseen.exe"))
               "Turning off the new-app default disabled an already discovered app"
    filterImplementation.rememberApplications ["seen-default-off.exe"]
    filter.isTabbingEnabledForAllProcessesByDefault <- true
    assertTrue (not(filter.getIsTabbingEnabledForProcess "seen-default-off.exe") && filter.getIsTabbingEnabledForProcess "next-new.exe")
               "Turning on the new-app default changed a previously discovered disabled app"
    settingValues.["enableTabbingByDefault"] <- box false
    // The App rules page lists the running apps, one row each.
    do
        let installed = [Diagnostics.Process.GetCurrentProcess().MainModule.FileName;Path.Combine(__SOURCE_DIRECTORY__,"Debug","WindowTabs.exe")]
        let aliasFolder = Path.Combine(__SOURCE_DIRECTORY__,"Debug","app-rule-alias")
        Directory.CreateDirectory(aliasFolder) |> ignore
        let aliasPath = Path.Combine(aliasFolder,Path.GetFileName installed.Head)
        File.Copy(installed.Head,aliasPath,true)
        settingValues.["includedPaths"] <- box (Set2<string>())
        settingValues.["excludedPaths"] <- box (Set2(List2(installed @ [aliasPath])))
        let on = Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        let saves = ref 0
        let appWindow = ref IntPtr.Zero
        rules.Value <- { new IFilterService with
            member _.isAppWindow hwnd = hwnd=appWindow.Value
            member _.isAppWindowStyle hwnd = filter.isAppWindowStyle hwnd
            member _.isTabbableWindow _ = false
            member _.isTabbingEnabledForAllProcessesByDefault with get() = true and set _ = ()
            member x.setIsTabbingEnabledForProcess path enabled = x.setIsTabbingEnabledForProcesses [path] enabled
            member _.setIsTabbingEnabledForProcesses paths enabled =
                lock on (fun () ->
                    saves.Value <- saves.Value+1
                    for path in paths do (if enabled then on.Add path else on.Remove path) |> ignore)
            member _.getIsTabbingEnabledForProcess path = lock on (fun () -> on.Contains path) }
        use form = new Form(ClientSize=Size(920,560),StartPosition=FormStartPosition.Manual,Location=Point(-20000,-20000),ShowInTaskbar=false,Font=SettingsUi.bodyFont())
        let view = ProgramView() :> ISettingsView
        form.Controls.Add(view.control)
        SettingsUi.apply form
        appWindow.Value <- form.Handle
        form.Show()
        let rec findList (control:Control) =
            match control with
            | :? SettingsTreeList as list -> Some list
            | _ -> control.Controls |> Seq.cast<Control> |> Seq.tryPick findList
        let list = findList view.control |> Option.get
        let clock = Diagnostics.Stopwatch.StartNew()
        // Showing the page and activating its window each rescan; wait for the list to settle.
        while (list.Roots.Count<1 || clock.ElapsedMilliseconds<1500L) && clock.ElapsedMilliseconds<10000L do
            Application.DoEvents()
            Threading.Thread.Sleep(20)
        let status = view.control.Controls |> Seq.cast<Control> |> Seq.choose(function :? Label as l -> Some l.Text | _ -> None) |> String.concat " | "
        assertTrue (list.Roots.Count>=1) ("The App rules page did not list its apps: "+status)
        assertTrue (list.Roots |> Seq.forall(fun item -> item.Checks.Length=3)) "App rules still have a number shortcut column"
        let apps() = list.Roots |> List.ofSeq
        let listed path = apps() |> List.tryFind(fun item -> String.Equals(item.Tag :?> string,path,StringComparison.OrdinalIgnoreCase))
        // Only running apps are listed: an app is set while it is open, and the rule of one that is
        // not running (an installer run once) stays saved without a row.
        assertTrue ((listed installed.Head).IsSome && (listed installed.[1]).IsNone && list.Roots |> Seq.forall(fun item -> item.Tag :? string))
                   "An app that is not running is listed, or a running one is missing"
        assertTrue (apps() |> List.filter(fun item -> AppIdentity.same (item.Tag :?> string) aliasPath) |> List.length = 1)
                   "A second installation duplicated the running app's rule row"
        let runningApp = (listed installed.Head).Value
        assertTrue (runningApp.Children.Count>0 && not runningApp.SeparatorAbove) "A running app does not list its windows"
        assertTrue (view.control.Controls.Find("enable-tabs-for-new-apps",true).Length=1) "The default for new apps is not on the App rules page"
        let newAppToggle = view.control.Controls.Find("enable-tabs-for-new-apps",true).[0]
        assertTrue (newAppToggle.PointToScreen(Point.Empty).Y < list.PointToScreen(Point.Empty).Y) "The new-app default was not moved above the application table"
        let tabs = 1
        let space item =
            list.SelectedItem <- item
            key list Keys.Space
        let isOn path = lock on (fun () -> on.Contains path)
        assertTrue (apps() |> List.forall(fun app -> app.check tabs=Some false)) "An app started with tabs on"
        let group (item:TreeListItem) =
            typeof<SettingsTreeList>.GetMethod("toggleCheck",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(list,[|box item;box 2|]) |> ignore
        let first = (listed installed.Head).Value
        assertTrue (first.checkEnabled 2) "Auto-group cannot be selected while tabs are off"
        group first
        assertTrue (first.check tabs=Some true && first.check 2=Some true && isOn installed.Head && grouping.Contains installed.Head) "Auto-group did not enable tabs"
        space first
        assertTrue (first.check 2=Some false && not (grouping.Contains installed.Head)) "Tabs off did not clear auto-group"
        for app in apps() do space app
        assertTrue (apps() |> List.forall(fun app -> app.check tabs=Some true) && isOn installed.Head) "Turning on each app's tabs did not save them"
        form.PerformLayout()
        Application.DoEvents()
        let allWindows = {id="locked";enabled=true;processPath=installed.Head;title="";alternatives=[];matchType= -1;field=AppOnly;groupId="project";groupName="Project"}
        grouping.Add installed.Head |> ignore
        let scanRule (rule:AppGroupingRule) dimmed =
            settingValues.["appGroupingRules"] <- box [rule]
            typeof<ProgramView>.GetMethod("populateNodes",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(view,[||]) |> ignore
            clock.Restart()
            while not (listed installed.Head |> Option.exists(fun row -> row.Dimmed=dimmed)) && clock.ElapsedMilliseconds<5000L do
                Application.DoEvents()
                Threading.Thread.Sleep(20)
            (listed installed.Head).Value
        let locked = scanRule allWindows true
        assertTrue (locked.Dimmed && not (locked.checkEnabled tabs) && not (locked.checkEnabled 2) && locked.check 2=Some true)
                   "An app covered by an all-windows rule lost its read-only row or saved preference"
        group locked
        assertTrue (locked.check 2=Some true) "A disabled auto-group box was toggled"
        let editable = scanRule {allWindows with field=WindowTitle;title="Home";matchType=3} false
        assertTrue (not editable.Dimmed && editable.checkEnabled tabs && editable.checkEnabled 2) "A title rule left the app row disabled"
        settingValues.["appGroupingRules"] <- box ([] : AppGroupingRule list)
        grouping.Remove installed.Head |> ignore
        appWindow.Value <- IntPtr.Zero
        typeof<ProgramView>.GetMethod("populateNodes",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(view,[||]) |> ignore
        clock.Restart()
        while list.Roots.Count>0 && clock.ElapsedMilliseconds<5000L do
            Application.DoEvents()
            Threading.Thread.Sleep(20)
        assertTrue (list.Roots.Count=0) "An application that exited stayed in the list"
        form.Close()
        File.Delete(aliasPath)
        rules.Value <- filter
    // The restore result stays above the windows still being restored, marks each state's count
    // and shows a long path title in full, wrapped.
    let longTitle = @"WindowTabs - C:\Projects\WindowTabs\WtProgram\bin\Debug\net48\WindowTabs.exe --settings --workspace"
    for mode in [LightTheme;DarkTheme] do
        preferences <- {preferences with mode=mode}
        ThemeService.publishPreferences preferences
        // Given a way to launch apps, apps that are not running are offered once.
        let finish = ref None
        let partial = WorkspaceRestoreResult.Of("Workspace 4",17,["neovide.exe",longTitle;"notepad.exe","Notes"],["code.exe","Access is denied."])
        use dialog = new WorkspaceRestoreDialog({partial with launchable=[@"C:\Apps
eovide.exe";@"C:\Apps
otepad.exe"]},
                                                (fun _ shown -> finish.Value <- Some shown))
        dialog.StartPosition <- FormStartPosition.Manual
        dialog.Location <- Point(-20000,-20000)
        dialog.Show()
        Application.DoEvents()
        let rec all (control:Control) = seq { yield control; for child in control.Controls do yield! all child }
        assertTrue dialog.TopMost "Restore result could be covered by the windows being restored"
        use longResult = new WorkspaceRestoreDialog(WorkspaceRestoreResult.Of("Long workspace",0,[for i in 1..40 -> "app.exe",sprintf "%d %s" i longTitle],[]))
        longResult.StartPosition <- FormStartPosition.Manual
        longResult.Location <- Point(-20000,-20000)
        longResult.Show()
        Application.DoEvents()
        assertTrue (all longResult |> Seq.exists(function :? SettingsScrollBar as bar -> bar.Visible | _ -> false)) "A long restore result did not use the shared scrollbar"
        assertTrue (all longResult |> Seq.forall(function :? ScrollableControl as panel -> not panel.AutoScroll | _ -> true)) "A restore result retained a system scrollbar"
        longResult.Close()
        let marks = all dialog |> Seq.choose(function :? RestoreMark as mark -> Some(mark.State,mark.Active) | _ -> None) |> Seq.truncate 3 |> List.ofSeq
        assertTrue (marks=[Restored,true;NotFound,true;Failed,true]) (sprintf "Restore states lack their marks: %A" marks)
        // A clean restore shows only its restored count, not states with none in them.
        use clean = new WorkspaceRestoreDialog(WorkspaceRestoreResult.Of("Workspace 5",18,[],[]))
        let cleanMarks = all clean |> Seq.choose(function :? RestoreMark as mark -> Some mark.State | _ -> None) |> List.ofSeq
        assertTrue (cleanMarks=[Restored]) (sprintf "A restore listed states with no windows: %A" cleanMarks)
        if mode=DarkTheme then
            clean.StartPosition <- FormStartPosition.Manual
            clean.Location <- Point(-20000,-20000)
            clean.Show()
            Application.DoEvents()
            use cleanImage = new Bitmap(clean.Width,clean.Height)
            clean.DrawToBitmap(cleanImage,Rectangle(Point.Empty,cleanImage.Size))
            cleanImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug","workspace-restore-clean.png"))
            clean.Close()
        let labels = all dialog |> Seq.choose(function :? Label as label -> Some label | _ -> None) |> List.ofSeq
        let squeeze (text:string) = text.Replace("\n","").Replace(" ","")
        assertTrue (labels |> List.exists(fun label -> squeeze label.Text=squeeze longTitle)) "Restore result cut a long window title short"
        assertTrue (labels |> List.forall(fun label -> label.Right<=label.Parent.ClientSize.Width)) "Restore result text overflowed its dialog"
        assertTrue (dialog.Summary.Contains(longTitle) && dialog.Summary.Contains("Access is denied.")) "Copied restore result lost a window"
        use image = new Bitmap(dialog.Width,dialog.Height)
        dialog.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "workspace-restore-%A.png" mode))
        let launchButton() = all dialog |> Seq.tryFind(fun control -> control.Name="launch-apps")
        assertTrue (launchButton() |> Option.exists(fun button -> button.Text=tr (Strings.Workspaces.launchApps 2))) "Restore result did not offer to launch the apps that are not running"
        assertTrue finish.Value.IsNone "On-demand launch started before the user clicked"
        (launchButton().Value :?> Button).PerformClick()
        assertTrue (launchButton() |> Option.exists(fun button -> not button.Enabled && button.Text=tr (Strings.Workspaces.launchingApps 2)) && finish.Value.IsSome)
                   "Launching apps did not show that it is under way"
        finish.Value.Value (partial.Then(WorkspaceRestoreResult.Of("Workspace 4",2,[],[]),["telegram.exe","Access is denied."]))
        Application.DoEvents()
        assertTrue (dialog.Result.restored=19 && dialog.Result.missing.IsEmpty && dialog.Result.failed.Length=2 && launchButton().IsNone)
                   (sprintf "Restore result was not updated after launching apps: %A" dialog.Result)
        dialog.Close()
        let mutable attempts = 0
        let autoStart _ shown =
            attempts <- attempts+1
            shown (WorkspaceRestoreResult.Of("Workspace 4",19,[],[]))
        use automatic = new WorkspaceRestoreDialog({partial with launchable=["editor.exe"]},autoStart,autoLaunch=true)
        automatic.StartPosition <- FormStartPosition.Manual
        automatic.Location <- Point(-20000,-20000)
        automatic.Show()
        Application.DoEvents()
        assertTrue (attempts=1 && automatic.Result.restored=19 && automatic.Result.missing.IsEmpty)
                   "Automatic launch did not retry once and show the updated result"
        automatic.Close()
    // Application mappings stay below the app list and save without a dialog.
    for mode in [LightTheme;DarkTheme] do
        handMade.Value <- draggedTogether()
        ungrouped.Clear()
        let appTabs = Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        // The settings window stands for this program's window, so App rules lists it as running.
        let appWindow = ref IntPtr.Zero
        rules.Value <- {new IFilterService with
            member _.isAppWindow hwnd = hwnd=appWindow.Value || filter.isAppWindow hwnd
            member _.isAppWindowStyle hwnd = filter.isAppWindowStyle hwnd
            member _.isTabbableWindow _ = false
            member _.isTabbingEnabledForAllProcessesByDefault with get() = true and set _ = ()
            member x.setIsTabbingEnabledForProcess path enabled = x.setIsTabbingEnabledForProcesses [path] enabled
            member _.setIsTabbingEnabledForProcesses paths enabled =
                lock appTabs (fun () -> for path in paths do (if enabled then appTabs.Add path else appTabs.Remove path) |> ignore)
            member _.getIsTabbingEnabledForProcess path = lock appTabs (fun () -> appTabs.Contains path)}
        preferences <- {preferences with mode=mode}
        ThemeService.publishPreferences preferences
        settingValues.["appGroupingRules"] <- box ([] : AppGroupingRule list)
        settingValues.["appGroupingTargets"] <- box ([] : AppGroupingTarget list)
        use form = new Form(ClientSize=Size(1040,820),ShowInTaskbar=false,Font=SettingsUi.bodyFont())
        let view = ProgramView() :> ISettingsView
        form.Controls.Add(view.control)
        SettingsUi.apply form
        appWindow.Value <- form.Handle
        form.Show()
        let rec descendants (control:Control) = seq {
            yield control
            for child in control.Controls do yield! descendants child }
        let button (control:Control) text = descendants control |> Seq.pick(function :? Button as button when button.Text=text -> Some button | _ -> None)
        let shownForms() = Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.Visible) |> Seq.length
        let opened = shownForms()
        let groupView = descendants view.control |> Seq.pick(function :? AppGroupingRulesView as page -> Some page | _ -> None)
        assertTrue groupView.Visible "Application mappings were hidden behind a second page"
        // Hovering an (i) over a settings window that is not active keeps its popup open.
        assertTrue (SettingsHover.staysOpen(true,false,false) && SettingsHover.staysOpen(false,true,false) && not(SettingsHover.staysOpen(false,false,false)))
                   "A hover popup closed while the pointer was on its button or popup"
        // Each section explains itself on hover beside its heading.
        let helps = descendants view.control |> Seq.choose(function :? SettingsHelpButton as help -> Some help.AccessibleDescription | _ -> None) |> Set.ofSeq
        assertTrue (helps.Contains(tr Strings.AppRules.description) && helps.Contains(tr Strings.AppRules.groupRulesHelp))
                   "App rules or Groups across apps has no explanation beside its heading"
        // Groups across apps is part of App rules: its heading is a step below the page's.
        let groupingCaption = descendants groupView |> Seq.find(fun control -> control.Name="grouping-caption")
        assertTrue (groupingCaption.Font.Size < SettingsUi.sectionFont().Size && groupingCaption.Font.Bold)
                   "Groups across apps has a heading as large as the page's"
        let tree = descendants groupView |> Seq.pick(function :? SettingsTreeList as list when list.Name<>"dragged-groups" -> Some list | _ -> None)
        // A dragged condition reserves its full height and pushes the add button beyond the slot.
        do
            use preview = new SettingsTreeList([TreeListColumn("",500,TextColumn)],Width=600,Height=200)
            let target = TreeListItem("",ChipAdd=true,ChipMenu=true)
            preview.Roots.Add target
            preview.Rebuild()
            let field name value = typeof<SettingsTreeList>.GetField(name,BindingFlags.Instance ||| BindingFlags.NonPublic).SetValue(preview,value)
            let origin = Rectangle(40,10,180,48)
            field "chipOrigin" (box origin)
            field "chipDragging" (box true)
            field "chipTarget" (box target)
            let add = preview.ChipAddBounds(target).Value
            let slot = typeof<SettingsTreeList>.GetField("chipSlot",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(preview) :?> Rectangle
            assertTrue (slot.Size=origin.Size && add.Left>slot.Right) "The drag placeholder overlaps the add button or loses the condition's height"
        assertTrue tree.AllowChipMove "Grouping rule chips cannot be moved between groups"
        let draggedTree = descendants groupView |> Seq.pick(function :? SettingsTreeList as list when list.Name="dragged-groups" -> Some list | _ -> None)
        /// App rules' own list, whose apps open to their windows, keeps its chevrons.
        let appListShowsExpanders (view:ISettingsView) =
            descendants view.control |> Seq.exists(function :? SettingsTreeList as list -> list.ShowExpanders && not (obj.ReferenceEquals(list,tree)) && not (obj.ReferenceEquals(list,draggedTree)) | _ -> false)
        let draggedHeader = descendants groupView |> Seq.find(fun control -> control.Name="dragged-header")
        let draggedCard = descendants groupView |> Seq.find(fun control -> control.Name="dragged-card")
        let saved() = settingValues.["appGroupingRules"] :?> AppGroupingRule list
        let targets() = settingValues.["appGroupingTargets"] :?> AppGroupingTarget list
        // With no groups the list is a single row tall, not a large empty box.
        do
            let dragged = handMade.Value
            handMade.Value <- []
            use empty = new AppGroupingRulesView(Width=900)
            handMade.Value <- dragged
            assertTrue (empty.Height <= Dpi.scale 36+Dpi.scale 8+2*Dpi.scale 6+Dpi.scale 36+Dpi.scale 2)
                       (sprintf "An empty Groups across apps is %d tall" empty.Height)
            // Its rounded card ends inside it, or the bottom corners are cut off.
            empty.PerformLayout()
            let card = empty.Controls |> Seq.cast<Control> |> Seq.find(fun control -> control.Tag=box "surface")
            assertTrue (card.Bottom<=empty.ClientSize.Height) (sprintf "The card ends at %d below a section %d tall" card.Bottom empty.ClientSize.Height)
            // Empty, it says what goes there.
            let emptyTree = card.Controls |> Seq.cast<Control> |> Seq.pick(function :? SettingsTreeList as list -> Some list | _ -> None)
            assertTrue (emptyTree.Roots.Count=0 && emptyTree.EmptyText=tr Strings.AppRules.noGroups) "An empty Groups across apps does not say what goes there"
            empty.CreateControl()
            use emptyImage = new Bitmap(empty.Width,empty.Height)
            empty.DrawToBitmap(emptyImage,Rectangle(Point.Empty,emptyImage.Size))
            emptyImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "grouping-empty-%A.png" mode))
        (button groupView (tr Strings.AppRules.addGroup)).PerformClick()
        // A group has no name: its row is its apps in order, with one button, delete.
        // Their rows never open, so the group lists keep no room for a chevron: their marks line
        // up with App rules' chevrons rather than one place to the right of them.
        assertTrue (not tree.ShowExpanders && not draggedTree.ShowExpanders && appListShowsExpanders view) "A group list keeps room for a chevron its rows never have"
        assertTrue (tree.RowActions=[DeleteGlyph] && tree.Roots.Count=1 && tree.Roots.[0].Text=""
                    && descendants groupView |> Seq.forall(fun control -> control.Name<>"group-name"))
                   (sprintf "A new group has a name, or can be renamed: %s" tree.Roots.[0].Text)
        let palette = SettingsColors.current()
        // The application drop-down keeps a fill of its own in a selected row, as the Browse
        // button does, instead of vanishing into the row's colour.
        let hoveredDropDown,_ = SettingsShapes.neutralColors palette true false
        assertTrue (SystemInformation.HighContrast || abs(int hoveredDropDown.R-int palette.selection.R) >= 6)
                   "A hovered drop-down is close to the colour of a selected row"
        assertTrue (tree.Parent.Width=groupView.ClientSize.Width && tree.Tag=box "surface") "Grouping rules still use a split list and editor layout"
        assertTrue (descendants groupView |> Seq.forall(fun control -> control.Name<>"group-target")) "A separate target selector remains above the grouping rows"
        let groupA = targets().Head.id
        assertTrue (targets().Length=1 && saved().IsEmpty && targets().Head.name=Localization.plain (Strings.AppRules.newGroup 1))
                   "An empty group was not saved under its number"
        let clickActionIn (tree:SettingsTreeList) (item:TreeListItem) action =
            // The list may be shorter than its rows: scroll the row into view and find where it is now.
            tree.EnsureVisible(item)
            let rowTop = [0..tree.Height-1] |> List.find(fun y -> tree.ItemAt(Point(Dpi.scale 20,y)) |> Option.exists(fun row -> obj.ReferenceEquals(row,item)))
            // A visible scroll bar takes its width from the columns, so the action buttons move left.
            let scrollWidth =
                tree.Controls |> Seq.cast<Control> |> Seq.tryFind(fun bar -> bar.Visible && bar.Right=tree.ClientSize.Width && bar.Height>bar.Width)
                |> Option.map(fun bar -> bar.Width) |> Option.defaultValue 0
            let point = Point(tree.ClientSize.Width-scrollWidth-Dpi.scale 58+action*Dpi.scale 26+Dpi.scale 12,rowTop+Dpi.scale (tree.RowHeight/2))
            let mouse = new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)
            let send method = typeof<SettingsTreeList>.GetMethod(method,BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(tree,[|box mouse|]) |> ignore
            send "OnMouseMove"
            // What the button said on hover, before the press puts the tip away.
            let tip = typeof<SettingsTreeList>.GetField("tooltipText",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(tree) :?> string
            send "OnMouseDown"
            tip
        let clickAction item action = clickActionIn tree item action
        // A group given a colour from a tab menu shows it as a dot on its row in place of the
        // group mark; with the colour gone, the mark is back.
        do
            let chosen = PaletteColor Theme.tabColorOrder.Head
            settingValues.["appGroupingTargets"] <- box (targets() |> List.map(fun group -> {group with color=Theme.formatTabColor chosen}))
            groupView.Reload()
            assertTrue (tree.Roots.[0].Swatch=Some(Theme.tabColor false chosen) && tree.Roots.[0].Glyph=NoGlyph) "A group's colour is not shown as a dot on its row"
            settingValues.["appGroupingTargets"] <- box (targets() |> List.map(fun group -> {group with color=""}))
            groupView.Reload()
            assertTrue (tree.Roots.[0].Swatch.IsNone && tree.Roots.[0].Glyph=GroupGlyph) "A group with its colour gone kept the dot"
        /// Presses the part of a row's chips that a hit test finds, wherever the list drew it.
        let pressChipPart hitTest (item:TreeListItem) =
            tree.EnsureVisible(item)
            let hit = typeof<SettingsTreeList>.GetMethod(hitTest,BindingFlags.Instance ||| BindingFlags.NonPublic)
            let point =
                seq { for y in 0..2..tree.Height-1 do for x in 0..2..tree.Width-1 -> Point(x,y) }
                |> Seq.find(fun point -> tree.ItemAt(point) |> Option.exists(fun row -> obj.ReferenceEquals(row,item))
                                         && not(isNull (hit.Invoke(tree,[|box point|]))))
            let mouse = new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)
            for method in ["OnMouseMove";"OnMouseDown";"OnMouseUp"] do
                typeof<SettingsTreeList>.GetMethod(method,BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(tree,[|box mouse|]) |> ignore
        // The "+" after a group's apps lists the apps that can join it.
        let menu = groupView.AddMenu
        // This test's own program: running, so App rules lists it until a group takes it.
        let selectedPath = Diagnostics.Process.GetCurrentProcess().MainModule.FileName
        menu.UpdateApplications [selectedPath;selectedPath.ToUpperInvariant();@"C:\Apps\browser.exe";@"D:\Other\browser.exe"]
        assertTrue (menu.Applications.Length=2) "Running application choices did not merge same-name executables across directories"
        // A scan of the windows really running may have come in meanwhile: list known apps first.
        let clickAdd row =
            menu.UpdateApplications []
            let previous = menu.Choice
            pressChipPart "chipAddAt" row
            let wait = Diagnostics.Stopwatch.StartNew()
            while menu.Choice=previous && wait.ElapsedMilliseconds<3000L do
                Application.DoEvents()
                Threading.Thread.Sleep(5)
        let pick path =
            let choice = menu.Choice.Value
            choice.SelectedIndex <- Array.findIndex (AppIdentity.same path) menu.Shown
        // The host of every Store app is named for what it stands for, with an icon of its own.
        assertTrue (ApplicationNames.label @"C:\Windows\System32\ApplicationFrameHost.exe"=tr Strings.AppRules.windowsApps
                    && ApplicationNames.label @"C:\Apps\browser.exe"="browser.exe")
                   "Store apps are not listed as Windows apps, or another app lost its file name"
        do
            use hostIcon = ApplicationNames.icon @"C:\Windows\System32\ApplicationFrameHost.exe" None :?> Bitmap
            let blue = hostIcon.GetPixel(Dpi.scale 3,Dpi.scale 3)
            assertTrue (blue.A=255uy && blue.B>200uy && blue.R<20uy) "Windows apps have no icon of their own"
        clickAdd tree.Roots.[0]
        // The list opens below the "+", with Browse… for an app that is not running, and adds
        // nothing until an app is picked: no row to fill in.
        let addBox = tree.RectangleToScreen((tree.ChipAddBounds tree.Roots.[0]).Value)
        assertTrue (menu.Choice.Value.DropDownAnchor=Some addBox && menu.DropDown |> Option.exists(fun window -> window.Visible)
                    && Array.exists (AppIdentity.same selectedPath) menu.Shown && menu.Choice.Value.ItemText(menu.Shown.Length)=tr Strings.AppRules.browseApplication
                    && saved().IsEmpty && tree.Roots.[0].Children.Count=0)
                   "The plus did not open the app list below itself, or it lacks Browse"
        let addAt = tree.PointToClient(Point(addBox.Left+addBox.Width/2,addBox.Top+addBox.Height/2))
        assertTrue (filterPress tree addAt WindowMessages.WM_LBUTTONDOWN && not menu.DropDown.Value.Visible)
                   "The same + reopened the app list from its hidden combo"
        clickAdd tree.Roots.[0]
        pick selectedPath
        // One row a group: its apps are chips after its name, not rows beneath it.
        assertTrue (saved().Length=1 && saved().Head.processPath=selectedPath && saved().Head.groupId=groupA && saved().Head.matchType= -1
                    && tree.Roots.[0].Children.Count=0 && tree.Roots.[0].Chips.Length=1 && tree.Roots.[0].ChipMenu && not tree.Roots.[0].Chips.Head.Removable
                    && tree.Roots.[0].Chips.Head.Text=IO.Path.GetFileName selectedPath)
                   "An app was not added to its group as a chip on the group's row"
        clickAdd tree.Roots.[0]
        assertTrue (menu.Shown |> Array.forall(fun path -> not(AppIdentity.same path selectedPath)) && saved().Length=1)
                   "The app list offered an app the group has already, or opening it changed the group"
        menu.DropDown |> Option.iter(fun window -> window.Close())
        Application.DoEvents()
        assertTrue (shownForms()=opened) "Editing group applications opened another window"
        let appList = descendants view.control |> Seq.pick(function :? SettingsTreeList as list -> Some list | _ -> None)
        let clock = Diagnostics.Stopwatch.StartNew()
        let mapped() = appList.Roots |> Seq.tryFind(fun row -> match row.Tag with :? string as path -> AppIdentity.same path selectedPath | _ -> false)
        let locked() = mapped() |> Option.exists(fun row -> row.Dimmed && not (row.checkEnabled 1) && not (row.checkEnabled 2))
        while not (locked()) && clock.ElapsedMilliseconds<5000L do Application.DoEvents(); Threading.Thread.Sleep(20)
        assertTrue (locked() && rules.Value.getIsTabbingEnabledForProcess selectedPath) "Adding an app to a group did not keep its row read-only with tabs enabled"
        (button groupView (tr Strings.AppRules.addGroup)).PerformClick()
        assertTrue (tree.Roots.Count=2 && tree.Roots.[1].Text="" && targets().[1].name=Localization.plain (Strings.AppRules.newGroup 2))
                   "A second group is not stored numbered after the first"
        clickAdd tree.Roots.[1]
        pick selectedPath
        assertTrue (saved().Length=1 && saved().Head.groupId=targets().[1].id && saved().Head.groupName=targets().[1].name && tree.Roots.[0].Chips.IsEmpty && tree.Roots.[1].Chips.Length=1)
                   (sprintf "Moving an application to another group created duplicate grouping rules: %A chips %d/%d roots %d"
                        (saved() |> List.map(fun rule -> rule.groupName,IO.Path.GetFileName rule.processPath)) tree.Roots.[0].Chips.Length tree.Roots.[1].Chips.Length
                        tree.Roots.Count)
        // A chip is a menu of which of the app's windows the group takes: all, or those whose
        // title, window class or command line matches, asked for in a dialog; and, set apart
        // last, leaving the group.
        let conditionMenu = groupView.ConditionMenu
        do
            let row = tree.Roots.[1]
            tree.EnsureVisible row
            let bounds = tree.ChipMenuBounds(row,0).Value
            let mouse = MouseEventArgs(MouseButtons.Right,1,bounds.X+bounds.Width/2,bounds.Y+bounds.Height/2,0)
            typeof<SettingsTreeList>.GetMethod("OnMouseDown",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(tree,[|box mouse|]) |> ignore
            assertTrue (conditionMenu.DropDown |> Option.exists(fun menu -> menu.Visible)) "Right-clicking a rule chip did not open its menu"
            assertTrue (not tree.Capture) "Right-clicking a rule started a drag"
            assertTrue (filterPress tree mouse.Location WindowMessages.WM_LBUTTONDOWN && not conditionMenu.DropDown.Value.Visible)
                       "Clicking the same rule chip again did not close its list"
        let chooseCondition index =
            pressChipPart "chipAt" tree.Roots.[1]
            assertTrue (conditionMenu.DropDown |> Option.exists(fun window -> window.Visible)
                        && conditionMenu.Choice.Value.ItemText(5)=tr Strings.AppRules.removeFromGroup
                        && conditionMenu.Choice.Value.SeparatorsBefore=[5]
                        && conditionMenu.Choice.Value.SelectedIndex=(match saved().Head.field with AppOnly -> 0 | WindowTitle -> 1 | CommandLine -> 2 | WindowClass -> 3 | RuleField.TabTitle -> 4)
                        && conditionMenu.Choice.Value.ItemText(1).StartsWith(tr Strings.AppRules.windowTitle)
                        && conditionMenu.Choice.Value.ItemText(2).StartsWith(tr Strings.AppRules.commandLine)
                        && conditionMenu.Choice.Value.ItemText(3).StartsWith(tr Strings.AppRules.windowClass)
                        && conditionMenu.Choice.Value.ItemText(2)=tr (Strings.AppRules.conditionChoice (tr Strings.AppRules.commandLine))
                        && conditionMenu.DropDown.Value.AccessibleName=tr Strings.AppRules.menuHeading
                        && not (conditionMenu.DropDown.Value.Items |> Seq.cast<ToolStripItem>
                            |> Seq.exists(function :? ToolStripControlHost as host -> (host.Control :? Label) && host.Control.Text=tr Strings.AppRules.menuHeading | _ -> false)))
                       "Pressing a chip did not open its menu directly on the choices, the menu cannot remove the app, that is not set apart, the current choice is not marked, or the fields are out of order"
            // Taken as from the list, so the current choice acts again.
            conditionMenu.Choice.Value.Choose index
        /// Drives the modal condition dialog once it opens, from a timer inside its loop; the
        /// driver must close it. Says whether it opened at all.
        let withDialog (drive:RuleConditionDialog -> unit) (act:unit -> unit) =
            use timer = new Timer(Interval=30)
            let mutable driven = false
            timer.Tick.Add(fun _ ->
                if not driven then
                    match Application.OpenForms |> Seq.cast<Form> |> Seq.tryPick(function :? RuleConditionDialog as dialog when dialog.Visible -> Some dialog | _ -> None) with
                    | Some dialog ->
                        driven <- true
                        timer.Stop()
                        drive dialog
                    | None -> ())
            timer.Start()
            act()
            driven
        let press (button:IButtonControl) = (button :?> Button).PerformClick()
        use alternatives = new RuleConditionDialog("Rules","Window title","","",["Store";"Settings";"Calculator"],3,"",fun _ _ -> None)
        let clickExample (example:LinkLabel) =
            let args = LinkLabelLinkClickedEventArgs(example.Links.[0])
            typeof<LinkLabel>.GetMethod("OnLinkClicked",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(example,[|box args|]) |> ignore
        clickExample alternatives.Examples.[0]
        clickExample alternatives.Examples.[2]
        clickExample alternatives.Examples.[0]
        assertTrue (alternatives.Pattern.Lines=[|"Store";"Calculator"|] && alternatives.Patterns=["Store";"Calculator"])
                   "Clicking titles did not append distinct editable lines in order"
        alternatives.Pattern.Text <- "Calc"
        assertTrue (alternatives.Patterns=["Calc"]) "Editing the input left a hidden alternative"
        // No tip on hover: the heading's (i) says what the chips do.
        assertTrue (tree.Roots.[1].ChipMenu && tree.Roots.[1].ChipTip=""
                    && descendants groupView |> Seq.forall(fun control -> control.Name<>"rule-condition"))
                   "A group's chip is not a menu, says something on hover, or a condition editor sits under the list"
        assertTrue (not (withDialog ignore (fun () -> chooseCondition 0)) && saved().Head.field=AppOnly)
                   "Choosing the whole app for a chip that takes it already opened a dialog or changed something"
        // A field opens its dialog ready for a pattern, which OK asks for before it closes. The
        // dialog says what the field is and lists its values in the app's open windows, a
        // click putting one in the pattern.
        let opened =
            withDialog (fun dialog ->
                // Contains, the usual way, is offered first and starts chosen.
                assertTrue (dialog.MatchType=3 && dialog.Method.SelectedIndex=0 && dialog.Method.ItemText(0)=tr Strings.Workspaces.contains
                            && dialog.Pattern.Text="" && dialog.Text=tr (Strings.AppRules.conditionFor (IO.Path.GetFileName selectedPath) (tr Strings.AppRules.windowTitle))
                            && dialog.Hint.Text=tr Strings.AppRules.windowTitleHint)
                           (sprintf "The condition dialog did not open ready for a pattern, or does not say what the field is: %s" dialog.Text)
                let heading = descendants dialog |> Seq.find(fun control -> control.Name="rule-examples-heading")
                assertTrue (dialog.Pattern.AccessibleName=tr Strings.AppRules.windowTitle &&
                            dialog.Pattern.AccessibleDescription=dialog.Hint.Text && dialog.Method.AccessibleName=tr Strings.Workspaces.matchMethod)
                           "The rule editor did not expose the translated field, hint and match method"
                assertTrue (heading.Text=tr (if dialog.Examples.IsEmpty then Strings.AppRules.noOpenWindows else Strings.AppRules.openWindowsNow) && heading.Text<>"")
                           "The dialog does not say whose values it lists, or that there are none"
                dialog.Examples |> List.tryHead |> Option.iter(fun example ->
                    clickExample example
                    assertTrue (dialog.Pattern.Text=example.Text && example.Text<>"") "Clicking a listed value did not put it in the pattern"
                    dialog.Pattern.Text <- "")
                press dialog.AcceptButton
                assertTrue (dialog.Visible && dialog.Status.Text=tr Strings.AppRules.requiredTitle && saved().Head.field=AppOnly)
                           "OK with no pattern closed the dialog, saved, or did not ask for one"
                assertTrue (dialog.Pattern.AccessibleDescription=dialog.Status.Text) "The rule editor still announced the hint instead of the error"
                dialog.Pattern.Lines <- [|"Anki";"Settings";"Calculator";"Notepad"|]
                assertTrue (dialog.Pattern.AccessibleDescription=dialog.Hint.Text) "The rule editor kept an outdated error after typing"
                let bar = descendants dialog |> Seq.pick(fun control -> match control with :? SettingsScrollBar as bar -> Some bar | _ -> None)
                assertTrue (bar.Visible && dialog.Pattern.ScrollBars=ScrollBars.None) "Overflowing conditions should use the settings scrollbar"
                key bar Keys.End
                assertTrue (WinUserApi.SendMessage(dialog.Pattern.Handle,EditControlMessages.EM_GETFIRSTVISIBLELINE,IntPtr.Zero,IntPtr.Zero).ToInt32()>0) "The settings scrollbar did not move the text"
                dialog.Pattern.Lines <- [|"1";"2";"3";"4";"5";"6";"7";"8"|]
                assertTrue (bar.LineStep=1) "Rule condition scrollbar should scroll one line per arrow press"
                key bar Keys.Home
                let firstLineNow() = WinUserApi.SendMessage(dialog.Pattern.Handle,EditControlMessages.EM_GETFIRSTVISIBLELINE,IntPtr.Zero,IntPtr.Zero).ToInt32()
                assertTrue (firstLineNow()=0) "Home key did not scroll rule pattern back to top"
                key bar Keys.Down
                assertTrue (firstLineNow()=1) (sprintf "Down arrow scrolled %d lines instead of 1" (firstLineNow()))
                WinUserApi.SendMessage(dialog.Pattern.Handle,0x020A,IntPtr(-120 <<< 16),IntPtr.Zero) |> ignore
                assertTrue (firstLineNow()>1) "Mouse wheel over rule pattern did not scroll the editor"
                dialog.Pattern.Lines <- [|"Anki";"Settings";"Calculator"|]
                assertTrue (not bar.Visible) "A scrollbar remained for three visible conditions"
                assertTrue (dialog.Pattern.ClientSize.Height >= 3 * dialog.Pattern.Font.Height) "Three patterns do not fit in the editor"
                press dialog.AcceptButton) (fun () -> chooseCondition 1)
        assertTrue (opened && saved().Length=1 && saved().Head.alternatives=["Settings";"Calculator"] && saved().Head.field=WindowTitle && saved().Head.title="Anki" && saved().Head.matchType=3
                    && tree.Roots.[1].Chips.Head.Note<>"")
                   (sprintf "A title condition was not saved from the dialog: %A" (saved() |> List.map(fun rule -> rule.field,rule.title,rule.matchType)))
        // The field it has comes back as saved; a pattern that cannot be compiled is refused and
        // said, and Cancel leaves the rule as it was.
        let opened =
            withDialog (fun dialog ->
                assertTrue (dialog.MatchType=3 && dialog.Pattern.Lines=[|"Anki";"Settings";"Calculator"|] && dialog.Status.Text="") "A chip's condition did not come back as saved"
                dialog.Pattern.Text <- "("
                dialog.Method.SelectedIndex <- 4
                assertTrue (dialog.MatchType=4) "The last way offered is not the regular expression"
                press dialog.AcceptButton
                assertTrue (dialog.Visible && dialog.Status.Text<>"" && saved().Head.matchType=3 && saved().Head.title="Anki")
                           "A pattern that cannot be compiled was saved, or nothing said so"
                press dialog.CancelButton) (fun () -> chooseCondition 1)
        assertTrue (opened && saved().Head.title="Anki" && saved().Head.matchType=3) "Cancel did not leave the condition as it was"
        // Another field starts afresh, the saved condition kept while the dialog is cancelled.
        let opened =
            withDialog (fun dialog ->
                assertTrue (dialog.Pattern.Text="" && dialog.MatchType=3) "Choosing another field kept the old pattern"
                press dialog.CancelButton) (fun () -> chooseCondition 2)
        assertTrue (opened && saved().Head.field=WindowTitle && saved().Head.title="Anki") "Cancelling another field's dialog changed the rule"
        chooseCondition 0
        assertTrue (saved().Head.field=AppOnly && saved().Head.title="" && saved().Head.matchType= -1 && tree.Roots.[1].Chips.Head.Note="")
                   "Back to the whole app did not clear the condition"
        // The group's box turns all its apps on or off.
        tree.SelectedItem <- tree.Roots.[1]
        regrouped.Clear()
        typeof<SettingsTreeList>.GetMethod("toggleCheck",BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(tree,[|box tree.SelectedItem;box 1|]) |> ignore
        assertTrue (not(saved().Head.enabled)) "The group's checkbox did not save its apps as disabled"
        // Turned off, the app's windows leave the group at once, as they join it when a rule is added.
        assertTrue (regrouped |> Seq.exists(fun path -> AppIdentity.same path selectedPath)) "Turning a group off did not regroup its apps' windows"
        // Turned off, the group's apps look it: muted, with grey icons.
        assertTrue (tree.Roots.[1].ChipsDimmed && not tree.Roots.[0].ChipsDimmed) "A turned-off group's apps do not look turned off"
        // The box has no column heading of its own: it sits by the buttons and names itself on hover.
        do
            let checkAt = typeof<SettingsTreeList>.GetMethod("checkAt",BindingFlags.Instance ||| BindingFlags.NonPublic)
            let point =
                seq { for y in 0..2..tree.Height-1 do for x in 0..2..tree.Width-1 -> Point(x,y) }
                |> Seq.find(fun point -> not(isNull (checkAt.Invoke(tree,[|box 1;box tree.Roots.[1];box point|]))))
            let mouse = new MouseEventArgs(MouseButtons.None,0,point.X,point.Y,0)
            typeof<SettingsTreeList>.GetMethod("OnMouseMove",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(tree,[|box mouse|]) |> ignore
            let tip = typeof<SettingsTreeList>.GetField("tooltipText",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(tree) :?> string
            assertTrue (tip=tr Strings.AppRules.enabled && point.X>tree.ClientSize.Width-Dpi.scale 100)
                       (sprintf "The Enabled box is not beside the buttons or has no hover tip: %A at %A" tip point)
        clock.Restart()
        while (mapped() |> Option.forall(fun row -> row.Dimmed)) && clock.ElapsedMilliseconds<5000L do Application.DoEvents(); Threading.Thread.Sleep(20)
        assertTrue (mapped() |> Option.exists(fun row -> not row.Dimmed && row.checkEnabled 2 && row.check 1=Some true && row.check 2=Some false)) "Disabling the group did not unlock the app row"
        form.PerformLayout()
        Application.DoEvents()
        assertTrue (not tree.ShowHeader && tree.ItemAt(Point(Dpi.scale 20,Dpi.scale 4)).IsSome) "Groups across apps still opens with a heading row"
        assertTrue (groupView.Height<=Dpi.scale (244+44) && groupView.Bottom<=view.control.ClientSize.Height)
                   (sprintf "Grouping tree is outside the page: %A in %A" groupView.Bounds view.control.ClientSize)
        // Groups made by dragging tabs show after the named ones, read only, and come apart in one go.
        // Each row is only its apps: they cannot be renamed, and a name of their own left less room;
        // the icon says on hover what the row is. Chips carry the icon of their own open window, and
        // a closed one its app's icon in grey.
        let isGrey (image:Image) =
            let bitmap = image :?> Bitmap
            let pixels = [ for x in 0..bitmap.Width-1 do for y in 0..bitmap.Height-1 -> bitmap.GetPixel(x,y) ] |> List.filter(fun pixel -> pixel.A>40uy)
            not pixels.IsEmpty && pixels |> List.forall(fun pixel -> abs(int pixel.R-int pixel.G)<=2 && abs(int pixel.G-int pixel.B)<=2)
        // An app that is not running and in no rule still has a grey icon: from where it last ran,
        // else a grey window.
        do
            let dragged = handMade.Value
            menu.UpdateApplications []
            handMade.Value <- [4712,"",[Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.Windows,"notepad.exe"),"Closed notes",IntPtr.Zero,GroupRestoreStatus.Remembered;
                                        "NOT-RUNNING-APP.EXE","",IntPtr.Zero,GroupRestoreStatus.Remembered]]
            groupView.Reload()
            let row = draggedTree.Roots |> Seq.exactlyOne
            assertTrue (row.Chips |> List.map(fun chip -> chip.Text)=["Closed notes";"NOT-RUNNING-APP.EXE"]
                        && row.Chips |> List.forall(fun chip -> not(isNull chip.Icon) && isGrey chip.Icon))
                       "A closed window of an app not running had no icon, or not a grey one"
            // A dragged group with a colour shows it as a dot in place of its mark.
            let chosen = PaletteColor Theme.tabColorOrder.Head
            handMade.Value <- [4713,Theme.formatTabColor chosen,["NOTEPAD.EXE","Notes - Notepad",IntPtr.Zero,GroupRestoreStatus.Remembered;"EXPLORER.EXE","Downloads",openWindow.Handle,GroupRestoreStatus.Temporary]]
            groupView.Reload()
            assertTrue (draggedTree.Roots.[0].Chips.[1].Note=tr Strings.AppRules.temporaryGroup)
                       "A temporary group member showed the duplicate title warning"
            assertTrue (draggedTree.Roots.Count=1 && draggedTree.Roots.[0].Swatch=Some(Theme.tabColor false chosen) && draggedTree.Roots.[0].Glyph=NoGlyph)
                       "A dragged group's colour is not shown as a dot on its row"
            handMade.Value <- dragged
        menu.UpdateApplications [Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.Windows,"notepad.exe")]
        groupView.Reload()
        let handMadeRow = draggedTree.Roots |> Seq.exactlyOne
        assertTrue (handMadeRow.Glyph=GroupGlyph && tree.Roots |> Seq.forall(fun row -> row.Glyph=GroupGlyph))
                   "Manual groups and groups across apps did not share the group icon"
        // In a panel of their own under the named groups, folded to its heading until opened,
        // the heading counting them; nothing of them is in the named groups' list.
        assertTrue (draggedHeader.Visible && not draggedCard.Visible && not groupView.DraggedOpen
                    && (descendants draggedHeader |> Seq.exists(fun control -> control.Name="dragged-caption" && control.Text=tr (Strings.AppRules.handMadeHeading 1)))
                    && tree.Roots |> Seq.forall(fun row -> row.ChipAdd))
                   "Dragged groups are not in a folded panel of their own with a counted heading"
        // The heading's chevron is a button of its own, pointing the way the panel is.
        let caption = descendants draggedHeader |> Seq.find(fun control -> control.Name="dragged-caption")
        let captionEvent name =
            typeof<Control>.GetMethod(name,BindingFlags.Instance ||| BindingFlags.NonPublic).Invoke(caption,[|box EventArgs.Empty|]) |> ignore
        captionEvent "OnMouseEnter"
        assertTrue (caption.ForeColor=(if SystemInformation.HighContrast then SystemColors.HotTrack else (SettingsColors.current()).accentText)) "The clickable heading did not highlight on hover"
        captionEvent "OnMouseLeave"
        assertTrue (caption.ForeColor=(SettingsColors.current()).text && not groupView.DraggedOpen) "Leaving the heading did not restore its resting state"
        let draggedToggle = descendants draggedHeader |> Seq.pick(function :? SettingsExpanderButton as button when button.Name="dragged-toggle" -> Some button | _ -> None)
        assertTrue (not draggedToggle.Open) "The folded panel's chevron points as if it were open"
        groupView.DraggedOpen <- true
        Application.DoEvents()
        assertTrue (draggedCard.Visible && draggedToggle.Open && draggedCard.Top>=draggedHeader.Bottom && draggedCard.Bottom<=groupView.Height)
                   (sprintf "Opening the dragged groups did not show their list under the heading: card %A in %d" draggedCard.Bounds groupView.Height)
        assertTrue (not handMadeRow.SeparatorAbove && handMadeRow.IconTip=tr Strings.AppRules.handMadeGroups)
                   "A dragged group's row is set apart by a line, or its icon does not say what it is"
        assertTrue (handMadeRow.Text="" && handMadeRow.Checks |> Array.forall Option.isNone
                    && handMadeRow.Chips |> List.map(fun chip -> chip.Text)=["Notes - Notepad";"Downloads"]
                    && handMadeRow.Chips |> List.forall(fun chip -> not chip.Removable && not(isNull chip.Icon))
                    && handMadeRow.Actions=Some [SaveTemplateGlyph;UngroupGlyph])
                   "A group made by dragging tabs is missing, editable, without icons, or cannot be taken apart"
        assertTrue (isGrey handMadeRow.Chips.Head.Icon) "A closed window's chip icon is not grey"
        // As the group is: a closed window greyed all over; an open one it cannot take back after
        // a restart, its title shared with another window's, says so on hover.
        let closedChip,openChip = handMadeRow.Chips.[0],handMadeRow.Chips.[1]
        assertTrue (closedChip.Faded && closedChip.Note="") "A closed window's chip is not greyed"
        assertTrue (not openChip.Faded && openChip.Note=tr Strings.AppRules.notKept) "An open window that will not come back after a restart does not say so"
        // A chip cut short shows its whole text on hover.
        let longTitle = String.replicate 12 "Long window title "
        let kept = handMadeRow.Chips
        handMadeRow.Chips <- [{ Text=longTitle; Icon=null; Removable=false; Faded=false; Note="" }]
        draggedTree.Rebuild()
        draggedTree.EnsureVisible(handMadeRow)
        let rowY = [0..draggedTree.Height-1] |> List.find(fun y -> draggedTree.ItemAt(Point(Dpi.scale 20,y)) |> Option.exists(fun row -> obj.ReferenceEquals(row,handMadeRow)))
                   |> fun top -> top+Dpi.scale (draggedTree.RowHeight/2)
        let tipAt x =
            let mouse = new MouseEventArgs(MouseButtons.None,0,x,rowY,0)
            typeof<SettingsTreeList>.GetMethod("OnMouseMove",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(draggedTree,[|box mouse|]) |> ignore
            typeof<SettingsTreeList>.GetField("tooltipText",BindingFlags.Instance ||| BindingFlags.NonPublic).GetValue(draggedTree) :?> string
        assertTrue ([0..4..draggedTree.Width-1] |> List.exists(fun x -> tipAt x=longTitle)) "A chip cut short did not show its whole text on hover"
        // Its icon says what the row is on hover and stays as it is: it cannot be pressed, so it
        // does not light up as the row buttons do.
        let iconX = [0..2..Dpi.scale 80] |> List.tryFind(fun x -> tipAt x=tr Strings.AppRules.handMadeGroups)
        assertTrue iconX.IsSome "A dragged group's icon did not say what it is"
        do
            let snapshot x =
                tipAt x |> ignore
                let image = new Bitmap(draggedTree.Width,draggedTree.Height)
                draggedTree.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
                image
            use away = snapshot 1
            use over = snapshot iconX.Value
            let unchanged =
                [max 0 (rowY-Dpi.scale 10)..min (draggedTree.Height-1) (rowY+Dpi.scale 10)] |> List.forall(fun y ->
                    [0..min (draggedTree.Width-1) (iconX.Value+Dpi.scale 20)] |> List.forall(fun x -> away.GetPixel(x,y)=over.GetPixel(x,y)))
            assertTrue unchanged "A dragged group's icon lit up on hover, as if it could be pressed"
        // With no name, its chips start where the names of the other rows start.
        do
            let layout = typeof<SettingsTreeList>.GetMethod("chipLayout",BindingFlags.Instance ||| BindingFlags.NonPublic)
            let name = typeof<SettingsTreeList>.GetMethod("nameLayout",BindingFlags.Instance ||| BindingFlags.NonPublic)
            let _,laid,_,_ = layout.Invoke(draggedTree,[|box handMadeRow;box 0;box 0|]) :?> (Rectangle * (int * Rectangle * Rectangle option) list * Rectangle option * int)
            let _,named = name.Invoke(tree,[|box tree.Roots.[0];box 0;box 0|]) :?> (Rectangle * Rectangle)
            let _,first,_ = laid.Head
            assertTrue (first.X=named.X) (sprintf "A dragged group's chips start at %d, names at %d" first.X named.X)
            // Three to a line, one width, filling it, however short their titles.
            handMadeRow.Chips <- [for i in 1..6 -> { Text=string i; Icon=null; Removable=false; Faded=false; Note="" }]
            let _,laid,_,lines = layout.Invoke(draggedTree,[|box handMadeRow;box 0;box 0|]) :?> (Rectangle * (int * Rectangle * Rectangle option) list * Rectangle option * int)
            let boxes = laid |> List.map(fun (_,box,_) -> box)
            let widths = boxes |> List.map(fun box -> box.Width) |> List.distinct
            // Up to its own name cell's end: its list keeps room for two buttons, the named one for one.
            let _,ownCell = name.Invoke(draggedTree,[|box handMadeRow;box 0;box 0|]) :?> (Rectangle * Rectangle)
            assertTrue (lines=2 && widths.Length=1 && boxes.[2].Y=boxes.[0].Y && boxes.[3].Y>boxes.[0].Y && boxes.[3].X=boxes.[0].X
                        && ownCell.Right-boxes.[2].Right < Dpi.scale 6+3)
                       (sprintf "A dragged group's chips are not three to a line filling it: %A, names end at %d" boxes ownCell.Right)
        tipAt 1 |> ignore
        handMadeRow.Chips <- kept
        draggedTree.Rebuild()
        let clickWindow x =
            let mouse = MouseEventArgs(MouseButtons.Left,1,x,rowY,0)
            typeof<SettingsTreeList>.GetMethod("OnMouseDown",BindingFlags.Instance ||| BindingFlags.NonPublic ||| BindingFlags.Public).Invoke(draggedTree,[|box mouse|]) |> ignore
        activatedWindows.Clear()
        clickWindow (draggedTree.Width/5)
        clickWindow (draggedTree.Width/2)
        assertTrue (List.ofSeq activatedWindows=[openWindow.Handle]) "Only the open chip should activate its window"
        // Chips that do not fit wrap onto more lines and the row grows; none are hidden behind a count.
        let oneLine = draggedTree.ContentHeight
        let shown = handMadeRow.Chips
        handMadeRow.Chips <- [for i in 1..12 -> { Text=sprintf "Window title %d" i; Icon=null; Removable=false; Faded=false; Note="" }]
        draggedTree.Rebuild()
        let wrapped = draggedTree.ContentHeight
        handMadeRow.Chips <- shown
        draggedTree.Rebuild()
        assertTrue (wrapped>=oneLine+2*Dpi.scale 24 && draggedTree.ContentHeight=oneLine)
                   (sprintf "Chips that do not fit did not wrap: %d for one line, %d with twelve, %d again" oneLine wrapped tree.ContentHeight)
        use image = new Bitmap(form.Width,form.Height)
        form.DrawToBitmap(image,Rectangle(Point.Empty,image.Size))
        image.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "grouping-app-tree-%A.png" mode))
        clickAdd tree.Roots.[1]
        Application.DoEvents()
        menu.DropDown |> Option.iter(fun window ->
            use dropdownImage = new Bitmap(window.Width,window.Height)
            window.DrawToBitmap(dropdownImage,Rectangle(Point.Empty,dropdownImage.Size))
            dropdownImage.Save(Path.Combine(__SOURCE_DIRECTORY__,"Debug",sprintf "grouping-app-choices-%A.png" mode))
            window.Close())
        Application.DoEvents()
        tree.Focus() |> ignore
        // An app leaves its group from its chip's menu.
        chooseCondition 5
        assertTrue (saved().IsEmpty && targets().Length=2) "Removing an app's chip deleted the group or kept the app"
        groupView.Reload()
        assertTrue (tree.Roots.Count=2 && tree.Roots.[1].Chips.IsEmpty) "An empty group was lost on reload"
        clickAdd tree.Roots.[1]
        pick selectedPath
        // Deleting the first group closes the numbers up: the second becomes Group 1, with its app.
        tree.SelectedItem <- tree.Roots.[0]
        key tree Keys.Delete
        assertTrue (saved().Length=1 && targets().Length=1 && tree.Roots.Count=1
                    && targets().Head.name=Localization.plain (Strings.AppRules.newGroup 1) && saved().Head.groupName=targets().Head.name
                    && tree.Roots.[0].Chips.Length=1)
                   (sprintf "Deleting the first group did not renumber the next or lost its app: %A" (targets() |> List.map(fun target -> target.name)))
        (button groupView (tr Strings.AppRules.addGroup)).PerformClick()
        tree.SelectedItem <- tree.Roots.[0]
        key tree Keys.Delete
        assertTrue (saved().IsEmpty && targets().Length=1) "Deleting a group left its application mappings behind"
        let windows = Environment.GetFolderPath Environment.SpecialFolder.Windows
        let files = [Path.Combine(windows,"notepad.exe");Path.Combine(windows,"explorer.exe")]
        menu.UpdateApplications files
        groupView.Reload()
        let saveManual() = clickActionIn draggedTree draggedTree.Roots.[0] 0
        assertTrue (saveManual()=tr Strings.AppRules.saveRule && targets().Length=2 &&
                    (saved() |> List.map(fun rule -> rule.processPath))=files)
                   "Saving a manual group lost the executable path of an open or closed app"
        let legacy = saved() |> List.map(fun rule -> {rule with processPath=AppIdentity.key rule.processPath})
        settingValues.["appGroupingRules"] <- box legacy
        groupView.Reload()
        let chips = tree.Roots.[1].Chips
        assertTrue (chips |> List.map(fun chip -> chip.Text)=["notepad.exe";"explorer.exe"] && saved()=legacy)
                   "Opening a name-only rule lost the executable casing or wrote settings"
        use expected = ApplicationNames.icon files.Head None :?> Bitmap
        let actual = chips.Head.Icon :?> Bitmap
        assertTrue (actual.Size=expected.Size &&
                    seq { for x in 0..actual.Width-1 do for y in 0..actual.Height-1 -> x,y }
                    |> Seq.forall(fun (x,y) -> actual.GetPixel(x,y)=expected.GetPixel(x,y)))
                   "A name-only rule did not recover its application icon"
        saveManual() |> ignore
        assertTrue (targets().Length=2 && saved().Length=2 && ungrouped.Count=0) "Saving again duplicated or removed a group"
        // Taking a group made by hand apart forgets it, through the program, and drops its row.
        let handMadeRow = draggedTree.Roots |> Seq.exactlyOne
        // The button said what it does while the pointer was on it.
        let tip = clickActionIn draggedTree handMadeRow 1
        assertTrue (tip=tr Strings.AppRules.ungroup) (sprintf "The ungroup button has no hover tip: %A" tip)
        // A one-word tip sits in a bubble its own size, not one widened to a window's minimum or
        // taller than its one line.
        let tipSize = TextRenderer.MeasureText(tr Strings.AppRules.ungroup,tree.Font)
        let tipWidth,tipHeight = tipSize.Width+2*Dpi.scale 12,tipSize.Height+2*Dpi.scale 8+Dpi.scale 7
        let bubbles = Application.OpenForms |> Seq.cast<Form> |> Seq.filter(fun form -> form.GetType().Name="SettingsHelpPopup") |> Seq.map(fun form -> form.Size) |> List.ofSeq
        assertTrue (bubbles |> List.exists(fun size -> size.Width<=tipWidth+2 && size.Height<=tipHeight+2))
                   (sprintf "The ungroup tip's bubble is larger than its text: %A for %dx%d" bubbles tipWidth tipHeight)
        assertTrue (List.ofSeq ungrouped=[4711] && draggedTree.Roots.Count=0 && not draggedHeader.Visible)
                   "Ungrouping a group made by hand did not forget it, kept its row, or left its empty panel up"
        form.Close()
        rules.Value <- filter
    printfn "PASS: input validation, no-op changes, HSV colours, repeated popup dismissal, shortcut recording, grouping rule editors and light/dark renders."

TestInit.run main
