namespace Bemo
open System
open System.IO
open System.Windows.Forms
open System.Diagnostics
open System.Collections.Generic

type GroupTemplateLauncher(launches:WindowLaunchTracker) =
    let os = OS()
    let captureTimers = HashSet<Timer>()

    member _.Edit(template:GroupTemplate) =
        if not (launches.ShowProgress template.id) then
            // A posted palette command can run before its transient foreground owner is disposed.
            use owner = new Form(ShowInTaskbar=false)
            use editor = new GroupTemplateEditor(template)
            editor.Shown.Add(fun _ -> DebugLog.writef "Group template editor shown: hwnd=%A bounds=%A" editor.Handle editor.Bounds)
            editor.ShowDialog(owner) |> ignore
            DebugLog.writef "Group template editor closed: saved=%b" editor.Saved.IsSome

    member _.Save(hwnd:IntPtr) =
        DebugLog.writef "Group template capture requested: hwnd=%A waiting=%d" hwnd captureTimers.Count
        let failed() = Notice.error (tr Strings.GroupTemplates.title) (tr Strings.GroupTemplates.captureFailed)
        if captureTimers.Count>0 then Notice.show (tr Strings.GroupTemplates.title) (tr Strings.GroupTemplates.saving) else
        match Services.desktop.groups.list |> List.tryFind(fun group -> group.windows.contains((=) hwnd)) with
        | None -> failed()
        | Some group ->
            let windows = group.windows.list
            let items = windows |> List.map(fun window ->
                let app = try os.windowFromHwnd(window).pid.processPath with _ -> ""
                let title = try os.windowFromHwnd(window).text with _ -> ""
                GroupTemplates.capture app window,title)
            // Shell automation runs off the owner STA; the captured tab order remains stable.
            let task = Threading.Tasks.Task.Run(fun () ->
                List.map2(fun hwnd (item,title) ->
                    try
                        match Shell.getShellFolder hwnd with
                        | Some folder -> WindowLaunch.item folder.path,title
                        | None -> item,title
                    with _ -> item,title) windows items)
            let timer = new Timer(Interval=100)
            captureTimers.Add timer |> ignore
            let since = DateTime.UtcNow
            timer.Tick.Add(fun _ ->
                if task.IsCompleted || DateTime.UtcNow-since>TimeSpan.FromSeconds 3.0 then
                    timer.Stop()
                    timer.Dispose()
                    captureTimers.Remove timer |> ignore
                    let captured = if task.Status=Threading.Tasks.TaskStatus.RanToCompletion then task.Result else items
                    DebugLog.writef "Group template capture completed: task=%A items=%d" task.Status captured.Length
                    GroupTemplates.saveNew None captured)
            timer.Start()

    interface IDisposable with
        member _.Dispose() =
            for timer in captureTimers do timer.Stop(); timer.Dispose()
            captureTimers.Clear()
