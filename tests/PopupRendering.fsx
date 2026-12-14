// First-show/theme checks; uses off-screen HWNDs and isolated settings.
#r "System.Drawing"
#r "System.Windows.Forms"
#r "Debug/Win32.dll"
#r "Debug/WindowTabs.exe"
open System
open System.Drawing
open System.IO
open System.Windows.Forms
open Bemo

let check condition message = if not condition then failwith message
let sameColor (expected:Color) (actual:Color) = expected.ToArgb()=actual.ToArgb()
let composited (control:Control) =
    (WinUserApi.GetWindowLong(control.Handle,WindowLongFieldOffset.GWL_EXSTYLE).ToInt64() &&& 0x02000000L)<>0L

type PaintProbe(validate:unit -> unit) =
    inherit NativeWindow()
    let mutable paints = 0
    member _.Paints = paints
    override this.WndProc(message:byref<Message>) =
        if message.Msg=0x000F then
            validate()
            paints <- paints+1
        base.WndProc(&message)
    interface IDisposable with
        member this.Dispose() = this.ReleaseHandle()

let referenceSwitcherShadow dpi width height =
    let padding = Dpi.scaleAt dpi 28
    let radius = float (Dpi.scaleAt dpi 12)
    let offset = float (Dpi.scaleAt dpi 6)
    let sigma = float (Dpi.scaleAt dpi 10)
    let w,h = width+padding*2,height+padding*2
    let halfW,halfH = float width/2.0,float height/2.0
    let distance x y =
        let dx,dy = abs(x-halfW)-(halfW-radius),abs(y-halfH)-(halfH-radius)
        sqrt(max dx 0.0 ** 2.0 + max dy 0.0 ** 2.0) + min (max dx dy) 0.0 - radius
    let pixels = Array.zeroCreate<byte> (w*h*4)
    for y in 0..h-1 do
        for x in 0..w-1 do
            let px,py = float(x-padding)+0.5,float(y-padding)+0.5
            // The owned window sits above its owner, so leave the body transparent.
            if distance px py >= 0.0 then
                let d = max 0.0 (distance px (py-offset))
                let fade = min 1.0 (float (min (min x (w-1-x)) (min y (h-1-y))) / float (max 1 (Dpi.scaleAt dpi 4)))
                pixels.[(y*w+x)*4+3] <- byte (Math.Round(48.0 * exp(-d*d/(2.0*sigma*sigma)) * fade))
    pixels

let main() =
    // The dropdown halo exists; its exact shape is a matter of looks.
    check (SettingsPopupShadowPixels.create 96 180 340 |> Array.exists(fun value -> value>0uy)) "Dropdown halo is missing"
    // The halo's inside follows the popup's corners: around a 6px corner the pixel two in from the
    // popup's corner, outside a 10px one, is left clear, so none of the shadow falls on the popup itself.
    do
        let inside corner = (SettingsPopupShadowPixels.createRounded 96 180 340 corner).[((6+2)*(180+12)+6+2)*4+3]
        check (inside 10 > 0uy && inside 6 = 0uy) "The halo did not follow a smaller corner"
    for dpi,width,height in [96,320,180;144,960,420;96,15,10;144,37,37] do
        check (TaskSwitchShadowCache.get dpi width height = referenceSwitcherShadow dpi width height) "Optimized switcher shadow changed pixels"
    let cached = TaskSwitchShadowCache.get 96 320 180
    check (obj.ReferenceEquals(cached,TaskSwitchShadowCache.get 96 320 180)) "Repeated switcher layout regenerated its shadow"
    let scaled = TaskSwitchShadowCache.get 144 320 180
    check (scaled.Length<>cached.Length) "Shadow cache ignored DPI"
    check (not (obj.ReferenceEquals(cached,TaskSwitchShadowCache.get 96 321 180))) "Shadow cache ignored owner size"
    for width in 322..327 do TaskSwitchShadowCache.get 96 width 180 |> ignore
    let regenerated = TaskSwitchShadowCache.get 96 320 180
    check (not (obj.ReferenceEquals(cached,regenerated)) && cached=regenerated) "Shadow eviction changed pixels or failed to bound layout count"
    let original = Environment.CurrentDirectory
    let isolated = Path.Combine(__SOURCE_DIRECTORY__,"Debug","popup-test-"+Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory(isolated) |> ignore
    Environment.CurrentDirectory <- isolated
    try
        use settings = new Settings(true,saveDelay=0)
        let api = settings :> ISettings
        for mode in ["dark";"light";"dark"] do
            api.setValue("tabThemeMode",box mode)
            check (obj.ReferenceEquals(regenerated,TaskSwitchShadowCache.get 96 320 180)) "Theme changes invalidated theme-independent shadow pixels"
            let palette = SettingsColors.current()
            let list = TaskSwitchListControl(List2()) :> ITaskSwitchListControl
            check (sameColor palette.surface list.control.BackColor) "Switcher list starts in the wrong theme"
            let tree = list.control :?> SettingsTreeList
            for title in ["First window";"Second window";"Third window"] do tree.Roots.Add(TreeListItem(title))
            tree.Rebuild()
            list.select 0
            let switcher = TaskSwitchForm(list)
            use form = Control.FromHandle(switcher.hwnd) :?> Form
            form.Location <- Point(-20000,-20000)
            check (sameColor palette.surface form.BackColor) "Switcher HWND starts in the wrong theme"
            check (composited form) "Switcher children are not composited together"
            use formPaint = new PaintProbe(fun () ->
                check (sameColor palette.surface form.BackColor && sameColor palette.surface list.control.BackColor)
                      "Switcher received WM_PAINT before its theme was applied")
            formPaint.AssignHandle(form.Handle)
            let mutable shows = 0
            form.VisibleChanged.Add(fun _ ->
                if form.Visible then
                    shows <- shows+1
                    check (sameColor palette.surface form.BackColor && sameColor palette.surface list.control.BackColor)
                          "Switcher became visible before its theme was applied")
            // Exercise first show and reuse without activating the production Alt+Tab hook.
            for _ in 1..3 do
                let before = formPaint.Paints
                switcher.show()
                check (formPaint.Paints>before) "Switcher returned from Show without painting"
                use bitmap = new Bitmap(form.Width,form.Height)
                form.DrawToBitmap(bitmap,Rectangle(Point.Empty,bitmap.Size))
                check (sameColor palette.surface (bitmap.GetPixel(form.Width/2,form.Height-30))) "Switcher background mismatch"
                switcher.hide()
            check (shows=3) "Switcher show/hide cycle was skipped"

            use owner = new Form(Location=Point(-20000,-20000),StartPosition=FormStartPosition.Manual,ShowInTaskbar=false)
            let combo = new SettingsCombo([|"First";"Second";"Third"|])
            owner.Controls.Add(combo)
            owner.Show()
            for _ in 1..3 do
                use popup = combo.CreateDropDown().Value
                let frame = (popup.Items.[0] :?> ToolStripControlHost).Control :?> SettingsListFrame
                let assertTheme() =
                    for control in [popup :> Control;frame :> Control;frame.List :> Control] do
                        check (sameColor palette.hover control.BackColor) "Dropdown became visible with an unthemed layer"
                popup.Opening.Add(fun _ -> assertTheme())
                use popupPaint = new PaintProbe(assertTheme)
                popupPaint.AssignHandle(popup.Handle)
                popup.Show(owner,Point.Empty)
                check (popupPaint.Paints>0) "Dropdown returned from Show without painting"
                check (not popup.DropShadowEnabled) "Dropdown still uses the heavy directional system shadow"
                check (composited popup) "Dropdown children are not composited together"
                // The rows take the whole width, the same margin on both sides, whether they
                // scroll or not, so filtering them never moves them sideways; with all of them
                // in sight there is no bar over their edge.
                check (frame.List.ClientSize.Width=frame.ClientSize.Width)
                      (sprintf "The dropdown's rows did not take the whole width: %d of %d" frame.List.ClientSize.Width frame.ClientSize.Width)
                check (frame.Controls |> Seq.cast<Control> |> Seq.forall(fun control -> obj.ReferenceEquals(control,frame.List) || not control.Visible))
                      "A dropdown whose rows all fit showed a scroll bar"
                assertTheme()
                popup.Refresh()
                use bitmap = new Bitmap(popup.Width,popup.Height)
                popup.DrawToBitmap(bitmap,Rectangle(Point.Empty,bitmap.Size))
                check (sameColor palette.hover (bitmap.GetPixel(popup.Width/2,2))) "Dropdown background mismatch"
                popup.Close()
                Application.DoEvents()
            owner.Close()
        // The notice comes to rest at the bottom right of the work area, where Windows shows its
        // own notifications, whole once it has slid in; a failure takes it away at once.
        use notice = new NoticeWindow()
        notice.show("Workspace 1","Saved with 2 windows",Info)
        let pumpFor (milliseconds:int64) =
            let clock = Diagnostics.Stopwatch.StartNew()
            while clock.ElapsedMilliseconds<milliseconds do
                Application.DoEvents()
                Threading.Thread.Sleep(10)
        pumpFor 600L
        let area = Screen.PrimaryScreen.WorkingArea
        check (notice.Visible && notice.Opacity=1.0) (sprintf "The notice did not finish coming in: opacity %f" notice.Opacity)
        check (notice.Right<=area.Right && area.Right-notice.Right<=Dpi.scale 24 && notice.Bottom<=area.Bottom && area.Bottom-notice.Bottom<=Dpi.scale 24)
              (sprintf "The notice is not at the bottom right of the work area: %A in %A" notice.Bounds area)
        // Its size is fixed, whatever the text, so one notice replacing another does not jump.
        let fixedSize = Size(Dpi.scale NoticeWindow.size.Width,Dpi.scale NoticeWindow.size.Height)
        check (notice.Size=fixedSize) (sprintf "A short notice is not the fixed size: %A" notice.Size)
        // A new notice replaces the one on screen by sliding it out, then sliding in itself.
        notice.show(String.replicate 4 "A long title ",String.replicate 12 "A much longer notice that has to wrap ",Progress)
        Application.DoEvents()
        check (notice.Visible && (notice.staysFor=Some 3000 || not SystemInformation.UIEffectsEnabled)) "A new notice put the one on screen away at once"
        pumpFor 600L
        check (notice.Visible && notice.Opacity=1.0 && notice.staysFor=None) "A new notice did not come in in place of the old one"
        check (notice.Size=fixedSize) (sprintf "A long notice changed the notice's size: %A" notice.Size)
        let progressBounds = notice.Bounds
        notice.show(String.replicate 4 "A long title ","19 of 22 windows grouped.\r\nWaiting for 2 more windows…",Progress)
        pumpFor 70L
        check (notice.Visible && notice.Bounds=progressBounds && notice.Opacity=1.0)
              "Progress updates slid the existing notice away"
        notice.show(String.replicate 4 "A long title ","One item failed",Warning,[Entry("Editor","Window closed")])
        check (notice.Visible && notice.Opacity=1.0 && notice.staysFor=Some 30000 &&
               notice.Bottom=progressBounds.Bottom && notice.Height>progressBounds.Height)
              "The result did not replace progress in place with its failure details"
        let progress = "Opening 1 of 2"
        notice.show("Template",progress,Progress)
        notice.dismissProgress progress
        check (notice.Visible && notice.staysFor=Some 30000 && notice.waitingTitles.IsEmpty)
              "Completing a queued launch lost the warning or left stale progress"
        notice.hideNow()
        notice.show("Template",progress,Progress)
        notice.dismissProgress (String(progress.ToCharArray()))
        pumpFor 400L
        check notice.Visible "Another launch dismissed identical progress"
        notice.dismissProgress progress
        pumpFor 400L
        check (not notice.Visible) "Progress remained visible after a successful launch"
        // How long each kind stays: an error until it is closed, as work in progress until replaced.
        // A confirmation is read at a glance, so it stays briefly; what lists windows stays to be read.
        for kind,stays in [Info,Some 3000;Reminder,Some 8000;Warning,Some 30000;Error,None;Progress,None] do
            notice.hideNow()
            notice.show("Workspace 1","Message",kind)
            pumpFor 600L
            check (notice.staysFor=stays && notice.isCountingDown=stays.IsSome)
                  (sprintf "A %A notice stays %A, counting down %b" kind notice.staysFor notice.isCountingDown)
        // Under the pointer it does not go; it counts again from the start once the pointer leaves.
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 600L
        let raise name (args:EventArgs) =
            typeof<Control>.GetMethod(name,Reflection.BindingFlags.Instance ||| Reflection.BindingFlags.NonPublic).Invoke(notice,[|box args|]) |> ignore
        raise "OnMouseEnter" EventArgs.Empty
        check (not notice.isCountingDown) "A notice under the pointer kept counting down"
        raise "OnMouseLeave" EventArgs.Empty
        check notice.isCountingDown "A notice did not count down again once the pointer left"
        // Its close button takes an error away, which would otherwise stay.
        notice.show("Workspace 1","Could not restore.",Error)
        pumpFor 600L
        raise "OnMouseEnter" EventArgs.Empty
        let close = notice.closeBounds
        let centre = Point(close.X+close.Width/2,close.Y+close.Height/2)
        raise "OnMouseUp" (new MouseEventArgs(MouseButtons.Left,1,centre.X,centre.Y,0))
        pumpFor 400L
        check (not notice.Visible) "The close button did not take the notice away"
        // A warning says what a restore did in its message's order: the apps restored as a
        // paragraph in the text colour, then each window left out, its title in the text colour
        // after a bullet and its app and why muted under it, set apart from the paragraph; a long
        // line wraps, so it is taller than one line each, and it stays half a minute to be read.
        let short = [Note "Restored: notepad.exe ×2";Entry("Report","Slow.exe · App is not running")]
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,short)
        pumpFor 600L
        let shortHeight = notice.Height
        check (notice.Visible && shortHeight>fixedSize.Height && notice.Width=fixedSize.Width && notice.staysFor=Some 30000)
              (sprintf "A warning listing windows is %A and stays %A" notice.Size notice.staysFor)
        let rows = notice.listed
        check ((rows |> List.map(fun row -> row.text,row.muted,row.bullet))=["Restored: notepad.exe ×2",false,false;"Report",false,true;"Slow.exe · App is not running",true,false])
              (sprintf "The listed lines are not the note, then an entry's title and its muted detail: %A" rows)
        let note,title,detail = rows.[0].bounds,rows.[1].bounds,rows.[2].bounds
        check (detail.Top=title.Bottom && title.Left=detail.Left && title.Left>note.Left && title.Top-note.Bottom>Dpi.scale 6)
              (sprintf "An entry's detail is not right under its title in its column, set apart from the note above: %A" rows)
        check (detail.Bottom<notice.Height && rows |> List.forall(fun row -> row.bounds.Top>Dpi.scale NoticeWindow.size.Height-Dpi.scale 8))
              (sprintf "The listed lines are not laid out under the message within the notice: %A in %A" rows notice.Size)
        notice.hideNow()
        let app = IO.Path.Combine(Environment.SystemDirectory,"cmd.exe")
        notice.show("Template","Items skipped",Warning,
                    [AppEntry("Command prompt","No new window",app,"");AppEntry("Unknown","Missing target","","")])
        pumpFor 600L
        let appRows = notice.listed
        check (appRows.Length=4 && appRows.[0].image.IsSome && not appRows.[0].bullet &&
               appRows.[2].image.IsNone && appRows.[2].bullet &&
               appRows |> List.forall(fun row -> row.bounds.Left=note.Left+Dpi.scale 24))
            "App warning failed to align the icon, fallback bullet and detail column"
        notice.hideNow()
        check notice.listed.IsEmpty "Hidden notification retained its icon rows"
        let long = String.replicate 6 @"C:\Users\someone\repository\dotFile\"+"tmp.txt"
        notice.hideNow()
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,List.head short::[Entry(long,"neovide.exe · App is not running")])
        pumpFor 600L
        check (notice.Height>shortHeight) (sprintf "A long listed line did not wrap: %d, one line each %d" notice.Height shortHeight)
        check (notice.Bottom<=area.Bottom && notice.Top>=area.Top) (sprintf "A taller notice left the work area: %A" notice.Bounds)
        // Past its limit the entries that do not fit are cut and counted after those that do,
        // and the note of the apps restored still opens the list, however long.
        let failures = [for i in 1..40 -> Entry(sprintf "Window %d" i,"app.exe · App would not start: Access is denied")]
        let restored = Note("Restored: "+String.concat ", " [for i in 1..12 -> sprintf "program%d.exe ×%d" i i])
        notice.hideNow()
        notice.show("Last session","Restored 78 windows, 40 not found",Warning,restored::failures)
        pumpFor 600L
        check (notice.Height<=Dpi.scale NoticeWindow.maxHeight && notice.Bottom<=area.Bottom && notice.Top>=area.Top)
              (sprintf "A very long list grew the notice past its limit: %A" notice.Bounds)
        let rows = notice.listed
        let shown = rows |> List.filter(fun row -> row.bullet) |> List.length
        let last = List.last rows
        check (shown>3 && shown<40 && rows.[0].text=restored.text && not rows.[0].muted && last.text=tr (Strings.Notices.more (40-shown)))
              (sprintf "The entries were not cut to the limit with a count of the rest after the note and those shown: %d shown, first %A, last %A" shown rows.[0] last)
        check (last.muted && not last.bullet && last.bounds.Left=rows.[1].bounds.Left && last.bounds.Top>rows.[1].bounds.Bottom)
              (sprintf "The count of entries cut is out of column or place: %A" last)
        check (last.bounds.Bottom<=notice.Height-Dpi.scale 4 && (rows |> List.pairwise |> List.forall(fun (above,below) -> below.bounds.Top>=above.bounds.Bottom)))
              (sprintf "The listed lines overlap or run past the notice: %A" rows)
        // It draws in either theme, its colours from the theme's palette.
        for mode in ["light";"dark"] do
            api.setValue("tabThemeMode",box mode)
            notice.hideNow()
            notice.show("Last session","Restored 78 windows, 40 not found",Warning,restored::failures)
            pumpFor 600L
            let palette = SettingsColors.current()
            check (sameColor palette.surface notice.BackColor) (sprintf "A %s notice is not on the theme's surface" mode)
            use bitmap = new Bitmap(notice.Width,notice.Height)
            notice.DrawToBitmap(bitmap,Rectangle(Point.Empty,bitmap.Size))
            check (sameColor palette.surface (bitmap.GetPixel(notice.Width-Dpi.scale 4,notice.Height/2))) (sprintf "A %s notice's margin is not the theme's surface" mode)
        notice.hideNow()
        notice.show("Last session","Restored 2 windows",Warning,List.replicate 200 (Entry(long,"")))
        pumpFor 600L
        check (notice.Bottom<=area.Bottom && notice.Top>=area.Top && notice.Height<=Dpi.scale NoticeWindow.maxHeight)
              (sprintf "A very long list left the work area: %A" notice.Bounds)
        // A window kept on top that came up after the notice does not cover the next one.
        use onTop = new Form(TopMost=true,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.Manual,
                             Bounds=Rectangle(notice.Left-Dpi.scale 40,notice.Top,Dpi.scale 120,Dpi.scale 120))
        onTop.Show()
        Application.DoEvents()
        notice.hideNow()
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 600L
        let rec isAbove (hwnd:IntPtr) =
            hwnd<>IntPtr.Zero && (hwnd=onTop.Handle || isAbove (WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_HWNDPREV)))
        check (not (isAbove (WinUserApi.GetWindow(notice.Handle,GetWindowConstants.GW_HWNDPREV)))) "A window kept on top covered the notice"
        onTop.Close()
        check (notice.Size=fixedSize) (sprintf "A notice after a list kept its height: %A" notice.Size)
        // While the session is locked a notice waits, the latest in place of the others, and comes
        // in at the unlock; one on screen when the session locks stops counting until the unlock.
        notice.hideNow()
        NoticeWindow.isLocked <- fun () -> true
        notice.show("Last session","Starting 2 apps…",Progress)
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,[Entry("Slow.exe","App is not running")])
        pumpFor 400L
        check (not notice.Visible) "A notice came in while the session was locked"
        NoticeWindow.isLocked <- SessionLock.IsLocked
        notice.sessionSwitched false
        pumpFor 600L
        check (notice.Visible && notice.staysFor=Some 30000 && notice.Height>fixedSize.Height && notice.isCountingDown)
              (sprintf "The notice held over the lock did not come in at the unlock: visible %b, stays %A" notice.Visible notice.staysFor)
        notice.sessionSwitched true
        check (notice.Visible && not notice.isCountingDown) "A notice kept counting down while the session was locked"
        notice.sessionSwitched false
        check notice.isCountingDown "A notice did not count down again after the unlock"
        // While a full-screen app is paused for, a notice waits, and comes in once the pause ends.
        notice.hideNow()
        FullScreenPause.set true
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 400L
        check (not notice.Visible && notice.waitingTitles=["Workspace 1"]) "A notice came in over a full-screen app"
        FullScreenPause.set false
        pumpFor 600L
        check (notice.Visible && notice.waitingTitles.IsEmpty) "The notice held over a full-screen app did not come in after it"
        // A video left in full screen on the main monitor while another is used: the shortcuts are
        // not paused, but the notice, which shows there, waits until it is gone.
        notice.hideNow()
        let covered = ref true
        NoticeWindow.monitorCovered <- (fun () -> covered.Value)
        notice.show("Workspace 1","Saved with 2 windows",Info)
        pumpFor 400L
        check (not notice.Visible && notice.waitingTitles=["Workspace 1"]) "A notice came in over a full-screen window on the main monitor"
        covered.Value <- false
        pumpFor 2600L
        check (notice.Visible && notice.waitingTitles.IsEmpty) "The notice held over a full-screen window on the main monitor did not come in after it"
        NoticeWindow.monitorCovered <- (fun () -> false)
        notice.hideNow()
        notice.show("Last session","Restored 2 windows, 1 not found",Warning,[Entry("Slow.exe","App is not running")])
        pumpFor 600L
        // A later notice waits behind a warning or an error rather than putting it away unread:
        // warnings and errors in order, of the others only the latest, after them.
        notice.show("Workspace 1","Saved with 2 windows",Info)
        notice.show("Shortcut","In use",Error)
        notice.show("Workspace 2","Saved with 3 windows",Info)
        pumpFor 400L
        check (notice.Visible && notice.staysFor=Some 30000 && notice.waitingTitles=["Shortcut";"Workspace 2"])
              (sprintf "A later notice put a warning away, or the wrong ones wait: %A" notice.waitingTitles)
        let closeNotice() =
            raise "OnMouseEnter" EventArgs.Empty
            raise "OnMouseUp" (new MouseEventArgs(MouseButtons.Left,1,centre.X,centre.Y,0))
            pumpFor 600L
        closeNotice()
        check (notice.Visible && notice.staysFor=None && notice.waitingTitles=["Workspace 2"])
              (sprintf "The error did not follow the closed warning: stays %A, waiting %A" notice.staysFor notice.waitingTitles)
        closeNotice()
        check (notice.Visible && notice.staysFor=Some 3000 && notice.waitingTitles.IsEmpty)
              (sprintf "The latest other notice did not follow the closed error: stays %A, waiting %A" notice.staysFor notice.waitingTitles)
        // An ordinary notice still takes the place of another at once.
        notice.show("Workspace 3","Saved with 4 windows",Info)
        check notice.waitingTitles.IsEmpty "An ordinary notice waited behind another ordinary one"
        notice.hideNow()
        check (not notice.Visible) "A notice taken away at once stayed visible"
        printfn "PASS: dark/light popup themes before visibility, composited HWNDs, repeated show/hide rendering and the notice's place, kinds and close button."
    finally Environment.CurrentDirectory <- original
TestInit.run main
