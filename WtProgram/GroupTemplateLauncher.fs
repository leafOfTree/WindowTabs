namespace Bemo
open System
open System.IO
open System.Windows.Forms
open System.Diagnostics
open System.Collections.Generic

type GroupTemplateLauncher(launches:WindowLaunchTracker) =
    let os = OS()
    let captureTimers = HashSet<Timer>()
    let mutable openEditor : (string * GroupTemplateEditor) option = None

    member _.Edit(template:GroupTemplate) =
        if not (launches.ShowProgress template.id) then
            match openEditor with
            | Some(_,existing) when not existing.IsDisposed ->
                if existing.WindowState=FormWindowState.Minimized then existing.WindowState <- FormWindowState.Normal
                existing.Activate()
            | _ ->
                // A posted palette command can run before its transient foreground owner is disposed.
                use owner = new Form(ShowInTaskbar=false)
                use editor = new GroupTemplateEditor(template)
                openEditor <- Some(template.id,editor)
                editor.Shown.Add(fun _ -> DebugLog.writef "Group template editor shown: hwnd=%A bounds=%A" editor.Handle editor.Bounds)
                try editor.ShowDialog(owner) |> ignore
                finally
                    match openEditor with
                    | Some(_,current) when obj.ReferenceEquals(current,editor) -> openEditor <- None
                    | _ -> ()
                DebugLog.writef "Group template editor closed: saved=%b" editor.Saved.IsSome

    member _.Save(hwnd:IntPtr) =
        DebugLog.writef "Group template capture requested: hwnd=%A waiting=%d" hwnd captureTimers.Count
        let failed() = Notice.error (tr Strings.GroupTemplates.title) (tr Strings.GroupTemplates.captureFailed)
        if captureTimers.Count>0 then Notice.show (tr Strings.GroupTemplates.title) (tr Strings.GroupTemplates.saving) else
        match Services.desktop.groups.list |> List.tryFind(fun group -> group.windows.contains((=) hwnd)) with
        | None -> failed()
        | Some group ->
            let windows = group.windows.list
            // A slow Shell query must not discard locations already captured for other tabs.
            let items = windows |> List.map(fun hwnd ->
                let window = os.windowFromHwnd hwnd
                let title = try window.text with _ -> ""
                let task =
                    if window.className="CabinetWClass" || window.className="ExploreWClass" then
                        Threading.Tasks.Task.Run(fun () -> Shell.templateFolder hwnd |> Option.map WindowLaunch.item)
                    else
                        let app = try window.pid.processPath with _ -> ""
                        Threading.Tasks.Task.FromResult(Some(GroupTemplates.capture app hwnd))
                task,title)
            let complete() =
                let captured = items |> List.map(fun (task,title) ->
                    (if task.Status=Threading.Tasks.TaskStatus.RanToCompletion then task.Result else None),title)
                DebugLog.writef "Group template capture completed: items=%d" captured.Length
                GroupTemplates.saveLive captured
            if items |> List.forall(fun (task,_) -> task.IsCompleted) then complete()
            else
                let timer = new Timer(Interval=100)
                captureTimers.Add timer |> ignore
                let since = DateTime.UtcNow
                timer.Tick.Add(fun _ ->
                    if items |> List.forall(fun (task,_) -> task.IsCompleted) || DateTime.UtcNow-since>TimeSpan.FromSeconds 3.0 then
                        timer.Stop()
                        timer.Dispose()
                        captureTimers.Remove timer |> ignore
                        complete())
                timer.Start()

    interface IDisposable with
        member _.Dispose() =
            match openEditor with
            | Some(_,editor) when not editor.IsDisposed ->
                try editor.Close() with _ -> ()
            | _ -> ()
            openEditor <- None
            for timer in captureTimers do timer.Stop(); timer.Dispose()
            captureTimers.Clear()
