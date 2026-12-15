namespace Bemo
open System
open System.IO
open System.Diagnostics
open System.Collections.Generic

module WindowLaunch =
    let item path : GroupTemplateItem = {target=path;arguments="";directory="";appId=""}

    /// Keep the process path for discovery. Only the launch goes through the alias.
    let aliasInfo (app:PackagedApp) item =
        ProcessStartInfo(app.Alias,item.arguments,UseShellExecute=false,WorkingDirectory=item.directory)

    let startPackage (app:PackagedApp) item =
        if not (String.IsNullOrEmpty app.Alias) then Process.Start(aliasInfo app item)
        elif not (String.IsNullOrWhiteSpace item.directory) then invalidOp (tr Strings.GroupTemplates.packageDirectory)
        else PackagedApp.Activate(app.Id,item.arguments)

    let shellInfo (path:string) =
        ProcessStartInfo(path,UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName path)

    /// Launch switches affect only the request, never which windows can match it.
    let private arguments (item:GroupTemplateItem) =
        if not (String.IsNullOrWhiteSpace item.arguments) then item.arguments else
        match Path.GetFileName(item.target).ToLowerInvariant() with
        | "brave.exe" | "chrome.exe" | "msedge.exe" | "chromium.exe" -> "--new-window"
        | "firefox.exe" -> "-new-window about:blank"
        | "explorer.exe" -> "/n"
        | _ -> item.arguments

    let isFolder target = Shell.isLocation target || Directory.Exists target

    let startInfo item =
        let info = ProcessStartInfo(UseShellExecute=true)
        let folder = isFolder item.target
        if folder then
            info.FileName <- Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")
            info.Arguments <- "/n,\""+item.target+"\""
        else
            info.FileName <- item.target
            info.Arguments <- arguments item
        info.WorkingDirectory <-
            if not(String.IsNullOrWhiteSpace item.directory) then item.directory
            elif Shell.isLocation item.target then ""
            elif folder then item.target
            else Path.GetDirectoryName item.target
        info

    /// An executable may delegate to a resident instance even while its launcher stays alive.
    let handoffTarget (associated:string -> string) (target:string) =
        let extension = Path.GetExtension target
        if String.IsNullOrEmpty extension then None
        elif extension.Equals(".exe",StringComparison.OrdinalIgnoreCase) then Some(target,None)
        else
            let app = associated extension
            if String.IsNullOrWhiteSpace app then None else Some(app,Some(Path.GetFileName target))

    let handoffPeriod = TimeSpan.FromSeconds 3.0

    let matchesHandoff wasOpen childAlive elapsed target (actualPath:string) (title:string) =
        not wasOpen && elapsed <= handoffPeriod &&
        target |> Option.exists(fun (app,document:string option) ->
            String.Equals(app,actualPath,StringComparison.OrdinalIgnoreCase) &&
            (document.IsNone || not childAlive) &&
            document |> Option.forall(fun name ->
                title.Split([|" - ";" — ";" – ";" • ";" | "|],StringSplitOptions.None)
                |> Array.exists(fun part -> String.Equals(part.Trim().TrimStart('*'),name,StringComparison.OrdinalIgnoreCase))))

    let processStart pid =
        try
            use owner = Process.GetProcessById pid
            Some owner.StartTime
        with _ -> None

    /// A chooser can hand off long after launch. Scope identity to one run and
    /// require the original process instance, even when Windows reuses a PID.
    type Residents(started:int -> DateTime option) =
        let known = Dictionary<int,string * DateTime>()
        let sameApp target path =
            match target with
            | Some(app,None) -> String.Equals(app,path,StringComparison.OrdinalIgnoreCase)
            | _ -> false

        member _.Remember(target,pid,path) =
            if sameApp target path then
                started pid |> Option.iter(fun time -> known.[pid] <- path,time)

        member _.HasApp target =
            known.Values |> Seq.exists(fun (path,_) -> sameApp target path)

        member _.Matches(target,pid,path:Lazy<string>) =
            match known.TryGetValue pid with
            | true,(app,time) when sameApp target app ->
                sameApp target path.Value && started pid=Some time
            | _ -> false

    /// A terminal can own many windows. Each hidden pseudoconsole identifies
    /// its client PID and the specific top-level window hosting that client.
    let consoleOwners() =
        let links = HashSet<int * IntPtr>()
        let seen = HashSet<IntPtr>()
        let next after = WinUserApi.FindWindowEx(IntPtr.Zero,after,"PseudoConsoleWindow",null)
        let mutable hwnd = next IntPtr.Zero
        while hwnd<>IntPtr.Zero && seen.Add hwnd do
            let owner = WinUserApi.GetWindow(hwnd,GetWindowConstants.GW_OWNER)
            if owner<>IntPtr.Zero then
                links.Add(Win32Helper.GetWindowProcessId hwnd,owner) |> ignore
            hwnd <- next hwnd
        links

    let matchesConsole (owners:Lazy<HashSet<int * IntPtr>>) (before:Set<IntPtr>) pid hwnd =
        not (before.Contains hwnd) &&
        pid |> Option.exists(fun client -> owners.Value.Contains(client,hwnd))

    /// Windows can reserve a hidden, empty frame before activating a packaged app.
    let emptyFrames() =
        let next after = WinUserApi.FindWindowEx(IntPtr.Zero,after,"ApplicationFrameWindow",null)
        let seen = HashSet<IntPtr>()
        let mutable hwnd = next IntPtr.Zero
        while hwnd<>IntPtr.Zero && seen.Add hwnd do hwnd <- next hwnd
        seen |> Seq.filter(fun frame -> WindowCloaking.IsCloaked frame && WindowCloaking.IsEmptyAppFrame frame)
             |> Set.ofSeq

    let matchesHosted wasOpen wasEmpty freshProcess expectedPid hostedPid =
        hostedPid>0 && expectedPid=Some hostedPid && (not wasOpen || (wasEmpty && freshProcess))

    /// Never accept an old HWND or a merely same-named application's unrelated child.
    let matches wasOpen expectedPid actualPid (expectedFolder:string option) (actualFolder:string option) =
        not wasOpen &&
        match expectedFolder with
        | Some folder -> actualFolder |> Option.exists(fun value -> String.Equals(folder.TrimEnd('\\'),value.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
        | None -> expectedPid |> Option.exists(fun pid -> pid=actualPid)
