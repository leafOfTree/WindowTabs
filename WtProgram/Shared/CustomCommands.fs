namespace Bemo
open System
open System.Diagnostics
open System.IO
open Bemo.Json

/// Track each generated field independently so editing the label does not change how the arguments follow the target.
type ProgramAutofill = { nameFromTarget:bool; argsFromPreset:bool }

module ProgramAutofill =
    let read (item:JToken) =
        match item.["autoName"],item.["autoArgs"] with
        | name,args when not (isNull name || isNull args) && name.Type=JTokenType.Boolean && args.Type=JTokenType.Boolean ->
            Some { nameFromTarget=name.ToObject<bool>(); argsFromPreset=args.ToObject<bool>() }
        | _ -> None
    let properties = function
        | Some fields -> [JProperty("autoName",fields.nameFromTarget); JProperty("autoArgs",fields.argsFromPreset)]
        | None -> []

/// A user-defined program, script or command that can be launched from a global shortcut, the
/// command palette or a mouse gesture. Kept in the settings file as `customCommands`.
type CustomCommand = {
    id: string
    name: string
    target: string
    args: string
    hidden: bool
    code: int
    autofill: ProgramAutofill option }

module CustomCommands =
    let key (command:CustomCommand) = "custom:"+command.id
    let displayName (name:string) (target:string) =
        if not (String.IsNullOrWhiteSpace name) then name.Trim()
        else
            let trimmed = target.Trim().Trim('"')
            try
                let file = Path.GetFileNameWithoutExtension trimmed
                if String.IsNullOrWhiteSpace file then trimmed else file
            with _ -> trimmed
    /// An id for an entry written by hand without one: the same on every read of the same file,
    /// so its shortcut can still be found and let go.
    let private derivedId (index:int) (target:string) (args:string) (name:string) =
        use sha = Security.Cryptography.SHA1.Create()
        let bytes = Text.Encoding.UTF8.GetBytes(sprintf "%d\n%s\n%s\n%s" index target args name)
        "auto-"+BitConverter.ToString(sha.ComputeHash bytes, 0, 8).Replace("-","").ToLowerInvariant()
    let read (token:JToken) =
        match token with
        | :? JArray as items ->
            items |> Seq.mapi(fun index item -> index,item) |> Seq.choose(fun (index,item) ->
                try
                    match item with
                    | :? JObject as obj ->
                        let id = obj.Value<string>("id")
                        let target = obj.Value<string>("target")
                        if String.IsNullOrWhiteSpace target then None
                        else
                            let name = match obj.Value<string>("name") with null -> "" | value -> value
                            let args = match obj.Value<string>("args") with null -> "" | value -> value
                            let hidden = match obj.["hidden"] with null -> false | _ -> obj.Value<bool>("hidden")
                            let code = match obj.["code"] with null -> 0 | _ -> obj.Value<int>("code")
                            Some { id=(if String.IsNullOrWhiteSpace id then derivedId index target args name else id)
                                   name=name; target=target; args=args; hidden=hidden; code=code; autofill=ProgramAutofill.read obj }
                    | _ -> None
                with _ -> None)
            |> Seq.distinctBy(fun c -> c.id) |> List.ofSeq
        | _ -> []
    let write (commands:CustomCommand list) =
        JArray(commands |> List.map(fun c ->
            let item = JObject(JProperty("id",c.id),JProperty("name",c.name),JProperty("target",c.target),
                               JProperty("args",c.args),JProperty("hidden",c.hidden),JProperty("code",c.code))
            for p in ProgramAutofill.properties c.autofill do item.Add(p)
            item))
    let upsert (commands:CustomCommand list) (command:CustomCommand) =
        let cleared =
            if command.code=0 then commands
            else commands |> List.map(fun other -> if other.id<>command.id && other.code=command.code then { other with code=0 } else other)
        if cleared |> List.exists(fun other -> other.id=command.id) then
            cleared |> List.map(fun other -> if other.id=command.id then command else other)
        else cleared @ [command]
    let remove (commands:CustomCommand list) (id:string) =
        commands |> List.filter(fun other -> other.id<>id)
    /// Runs an external program, script, folder or URI. When `hidden` is set, starts without a
    /// console window; errors are returned for the caller to report rather than thrown: the
    /// system's message, or none for a blank target, which the caller words.
    let tryExecuteWith (start:ProcessStartInfo -> Process) (allowForeground:int -> bool) (target:string) (args:string) (hidden:bool) : Result<unit,string option> =
        let target = if isNull target then "" else target.Trim()
        let args = if isNull args then "" else args.Trim()
        if String.IsNullOrWhiteSpace target then Result.Error None
        else
            try
                let startInfo = ProcessStartInfo(target,args)
                if hidden then
                    startInfo.UseShellExecute <- false
                    startInfo.CreateNoWindow <- true
                    startInfo.WindowStyle <- ProcessWindowStyle.Hidden
                else
                    startInfo.UseShellExecute <- true
                use launched = start startInfo
                // The shortcut runs in a background process. Pass foreground permission to
                // the launched app before it creates its window, when Windows permits it.
                if not hidden && not (isNull launched) then allowForeground launched.Id |> ignore
                Result.Ok()
            with error ->
                if hidden then
                    // Fall back to ShellExecute when the target is a shell verb or document.
                    try
                        let fallback = ProcessStartInfo(target,args,UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden)
                        use launched = start fallback
                        Result.Ok()
                    with fallbackError -> Result.Error(Some fallbackError.Message)
                else Result.Error(Some error.Message)
    let tryExecute target args hidden =
        tryExecuteWith Process.Start WinUserApi.AllowSetForegroundWindow target args hidden

    /// A shortcut can start a process before it has a window. Stop watching if the user
    /// switches away, and activate only a visible window owned by that launched process.
    let finishShortcutLaunch foreground origin pid (mainWindow:unit -> IntPtr) =
        if origin=IntPtr.Zero || foreground()<>origin then true
        else
            let hwnd = mainWindow()
            if hwnd=IntPtr.Zero then false
            else
                let window = OS().windowFromHwnd hwnd
                if Win32Helper.GetWindowProcessId(hwnd)<>pid then true
                elif not window.isVisible || window.hasStyleEx WindowsExtendedStyles.WS_EX_NOACTIVATE then false
                else
                    if not window.isMinimized && foreground()=origin then window.setForeground(true)
                    true

    let mutable private launchRequest = 0
    let tryExecuteFromShortcut origin target args hidden =
        launchRequest <- launchRequest+1
        let request = launchRequest
        let onStarted pid =
            let granted = WinUserApi.AllowSetForegroundWindow(pid)
            if origin<>IntPtr.Zero then
                try
                    let child = Process.GetProcessById(pid)
                    let timer = new Windows.Forms.Timer(Interval=100)
                    let elapsed = Stopwatch.StartNew()
                    let stop() =
                        timer.Dispose()
                        child.Dispose()
                    timer.Tick.Add(fun _ ->
                        try
                            if request<>launchRequest || elapsed.ElapsedMilliseconds>=5000L || child.HasExited ||
                               finishShortcutLaunch WinUserApi.GetForegroundWindow origin pid (fun () -> child.Refresh(); child.MainWindowHandle) then stop()
                        with
                        | :? InvalidOperationException | :? ComponentModel.Win32Exception -> stop())
                    try
                        child.Handle |> ignore // Pin this process identity before the shell's handle is released.
                        timer.Start()
                    with :? InvalidOperationException | :? ComponentModel.Win32Exception -> stop()
                with :? ArgumentException -> () // A launcher may already have exited.
            granted
        tryExecuteWith Process.Start onStarted target args hidden
