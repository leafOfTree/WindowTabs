namespace Bemo
open System
open System.IO
open System.Reflection
open System.Windows.Forms
open System.Windows.Automation

/// Explorer windows through the Shell.Application automation object, late bound so no
/// interop assemblies ship with the app.
module Shell =
    let private call (target:obj) name flags (args:obj[]) =
        target.GetType().InvokeMember(name,flags,null,target,args)
    let private get target name = call target name BindingFlags.GetProperty [||]
    let private invoke target name args = call target name BindingFlags.InvokeMethod args

    [<Runtime.InteropServices.DllImport("shell32.dll",CharSet=Runtime.InteropServices.CharSet.Unicode)>]
    extern bool private SHGetPathFromIDListW(byte[] pidl, Text.StringBuilder path)

    /// Prefer the Start menu shortcut so launcher arguments and the working directory survive selection.
    let private applicationTarget item =
        let shortcut =
            try
                match invoke item "ExtendedProperty" [|box "System.AppUserModel.BestShortcut"|] with
                | :? (byte[]) as pidl when pidl.Length>2 ->
                    let path = Text.StringBuilder(260)
                    if SHGetPathFromIDListW(pidl,path) then Some(path.ToString()) else None
                | _ -> None
            with :? TargetInvocationException -> None
        match shortcut with
        | Some path -> path
        | None ->
            let id = string(get item "Path")
            if String.IsNullOrWhiteSpace id || Path.IsPathRooted(id) then id
            else @"shell:AppsFolder\"+id

    let private withCom value action =
        if isNull value then raise (InvalidOperationException("Shell item unavailable"))
        try action value
        finally
            if not (isNull value) && Runtime.InteropServices.Marshal.IsComObject(value) then
                Runtime.InteropServices.Marshal.ReleaseComObject(value) |> ignore

    let tryApplicationName (target:string) =
        let prefix = @"shell:AppsFolder\"
        if not (target.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) then None
        else
            try
                withCom (Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true))) (fun shell ->
                    withCom (invoke shell "NameSpace" [|box "shell:AppsFolder"|]) (fun folder ->
                        withCom (invoke folder "ParseName" [|box (target.Substring(prefix.Length))|]) (fun item ->
                            string(get item "Name") |> Some |> Option.filter (String.IsNullOrWhiteSpace >> not))))
            with :? TargetInvocationException | :? Runtime.InteropServices.COMException | :? TypeLoadException | :? InvalidOperationException -> None

    /// AppsFolder combines desktop shortcuts with packaged apps registered for the current user.
    let installedApplications() =
        try
            withCom (Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true))) (fun shell ->
                withCom (invoke shell "NameSpace" [|box "shell:AppsFolder"|]) (fun folder ->
                    withCom (invoke folder "Items" [||]) (fun items ->
                        [| for index in 0..Convert.ToInt32(get items "Count")-1 do
                               try
                                   let name,target = withCom (invoke items "Item" [|box index|]) (fun item ->
                                       string(get item "Name"),applicationTarget item)
                                   if not (String.IsNullOrWhiteSpace name || String.IsNullOrWhiteSpace target) then
                                       yield name,target
                               with :? TargetInvocationException | :? InvalidOperationException -> () |])))
            |> Array.distinct
            |> Array.sortWith(fun (a,_) (b,_) -> StringComparer.CurrentCultureIgnoreCase.Compare(a,b))
        with :? TargetInvocationException | :? Runtime.InteropServices.COMException | :? TypeLoadException | :? InvalidOperationException -> [||]

    /// A folder on disk an Explorer window shows, and the name it shows for it.
    type ShellFolder = { path:string; title:string }

    // Home and Gallery have no named Shell alias on some Windows 11 builds.
    let private locations =
        [ "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}", "shell:::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}"
          "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "shell:MyComputerFolder"
          "::{645FF040-5081-101B-9F08-00AA002F954E}", "shell:RecycleBinFolder"
          "::{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", "shell:NetworkPlacesFolder"
          "::{E88865EA-0E1C-4E20-9AA6-EDCD0212C87C}", "shell:::{E88865EA-0E1C-4E20-9AA6-EDCD0212C87C}" ]

    let locationTarget path =
        let same value = String.Equals(value,path,StringComparison.OrdinalIgnoreCase)
        locations |> List.tryPick(fun (id,target) -> if same id || same target then Some target else None)

    let isLocation target =
        locationTarget target |> Option.exists(fun name -> String.Equals(name,target,StringComparison.OrdinalIgnoreCase))

    let private locationNames = lazy (
        try
            withCom (Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true))) (fun shell ->
                locations |> List.choose(fun (_,target) ->
                    try
                        withCom (invoke shell "NameSpace" [|box target|]) (fun folder ->
                            Some {path=target;title=string(get folder "Title")})
                    with _ -> None))
        with _ -> [])

    let locationName target =
        locationNames.Value |> List.tryFind(fun folder -> String.Equals(folder.path,target,StringComparison.OrdinalIgnoreCase))
        |> Option.map(fun folder -> folder.title) |> Option.defaultValue target

    /// Match the frame before reading the active tab so unrelated Shell views cannot interfere.
    let private readFolder includeLocations (hwnd:IntPtr) =
        let windowAt (windows:obj) index =
            try
                match invoke windows "Item" [|box index|] with
                | null -> None
                | window when Convert.ToInt64(get window "HWND")=hwnd.ToInt64() -> Some window
                | _ -> None
            with _ -> None
        let folderOf window =
            try
                match get (get window "Document") "Folder" with
                | null -> None
                | folder ->
                    let self = get folder "Self"
                    let path = string(get self "Path")
                    if unbox<bool>(get self "IsFileSystem") then Some { path=path; title=string(get folder "Title") }
                    elif includeLocations then locationTarget path |> Option.map(fun target -> {path=target;title=string(get folder "Title")})
                    else None
            with _ -> None
        if hwnd=IntPtr.Zero then None
        else
            try
                match Type.GetTypeFromProgID("Shell.Application") with
                | null -> None
                | shellType ->
                    let windows = invoke (Activator.CreateInstance(shellType)) "Windows" [||]
                    let count = Convert.ToInt32(get windows "Count")
                    match List.init count id |> List.choose (windowAt windows) with
                    | [] -> None
                    | [single] -> folderOf single
                    | tabs ->
                        let active = ExplorerTabs.ActiveTab(hwnd)
                        tabs |> List.tryFind(fun tab -> active<>IntPtr.Zero && ExplorerTabs.TabOf(tab)=active)
                        |> Option.orElse (if includeLocations then None else List.tryHead tabs)
                        |> Option.bind folderOf
            with _ -> None

    // Drop targets must always be file-system folders.
    let getShellFolder hwnd = readFolder false hwnd

    /// Only trust a complete address rooted at a known folder, never a window title.
    let resolveBreadcrumb (roots:ShellFolder list) (parts:string list) =
        match parts with
        | [] -> None
        | first::rest ->
            let valid (part:string) =
                not (String.IsNullOrWhiteSpace part) && part<>"." && part<>".." &&
                part.IndexOfAny(Path.GetInvalidFileNameChars())<0
            match roots |> List.filter(fun root -> root.title=first) with
            | [root] when List.forall valid rest ->
                Some(Path.Combine(Array.ofList(root.path::rest)))
            | [] ->
                // A drive label ends in (C:) even when Explorer prefixes the trail with This PC.
                match parts |> List.skipWhile(fun part ->
                    not (Text.RegularExpressions.Regex.IsMatch(part,@"\([A-Za-z]:\)$"))) with
                | drive::tail when List.forall valid tail ->
                    let path = drive.Substring(drive.Length-3,2) + @"\"
                    Some(Path.Combine(Array.ofList(path::tail)))
                | _ -> None
            | _ -> None

    /// Home can show an empty breadcrumb bar. Require Explorer's special view as well
    /// as the localized tab name to avoid mistaking a directory named Home for it.
    let private emptyBarLocation hwnd =
        let tab = ExplorerTabs.ActiveTab hwnd
        if tab=IntPtr.Zero then None else
        let mutable special = false
        WinUserApi.EnumChildWindows(tab,WNDENUMPROC(fun child _ ->
            special <- Win32Helper.GetClassName(child)="FileExplorer_FolderViewIsland"
            not special),IntPtr.Zero) |> ignore
        if not special then None else
        let title = Win32Helper.GetWindowText tab
        locationNames.Value |> List.tryFind(fun folder -> folder.title=title)
        |> Option.map(fun folder -> folder.path)

    /// Explorer windows can outlive their registration in Shell.Windows after a shell restart.
    let private breadcrumbPath hwnd =
        let bridge = WinUserApi.FindWindowEx(hwnd,IntPtr.Zero,"Microsoft.UI.Content.DesktopChildSiteBridge",null)
        if bridge=IntPtr.Zero then None else
        let root = AutomationElement.FromHandle bridge
        let bar = root.FindFirst(TreeScope.Descendants,PropertyCondition(AutomationElement.AutomationIdProperty,"PART_BreadcrumbBar"))
        if isNull bar then None else
        let parts =
            bar.FindAll(TreeScope.Descendants,PropertyCondition(AutomationElement.ClassNameProperty,"FileExplorerExtensions.BreadcrumbBarItemControl"))
            |> Seq.cast<AutomationElement> |> Seq.map(fun item -> item.Current.Name) |> Seq.toList
        if parts.IsEmpty then emptyBarLocation hwnd else
        withCom (Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application",true))) (fun shell ->
            ["Downloads";"My Video";"Personal";"My Pictures";"My Music";"Profile";"Desktop"]
            |> List.choose(fun name ->
                try
                    withCom (invoke shell "NameSpace" [|box ("shell:"+name)|]) (fun folder ->
                        withCom (get folder "Self") (fun item ->
                            Some {title=string(get folder "Title");path=string(get item "Path")}))
                with _ -> None)
            |> fun roots -> resolveBreadcrumb roots parts
            |> Option.filter Directory.Exists
            |> Option.orElseWith(fun () ->
                locationNames.Value |> List.tryFind(fun folder -> parts=[folder.title])
                |> Option.map(fun folder -> folder.path)))

    let templateFolder hwnd =
        try
            if Win32Helper.GetClassName(hwnd)<>"CabinetWClass" then None else
            match readFolder true hwnd with
            | Some folder -> Some folder.path
            | None -> breadcrumbPath hwnd
        with _ -> None

/// What dropping files on an Explorer tab does, decided as Explorer decides: a move within one
/// drive and a copy across drives, Ctrl to copy and Shift to move. Files already in the folder,
/// such as those dragged back onto their own window's tab, are left where they are.
module DropRules =
    let private same (a:string) (b:string) = String.Equals(a,b,StringComparison.OrdinalIgnoreCase)
    let effect (allowed:DragDropEffects) ctrl shift (files:string list) (folder:string) =
        try
            let trimmed (path:string) = path.TrimEnd('\\')
            let inFolder file =
                match Path.GetDirectoryName(file:string) with
                | null -> false
                | parent -> same (trimmed parent) (trimmed folder)
            let sameDrive = files |> List.forall(fun file -> same (Path.GetPathRoot(file:string)) (Path.GetPathRoot(folder)))
            let wanted =
                // A drive itself has no folder to leave; Explorer would only link to it.
                let isRoot file = isNull (Path.GetDirectoryName(file:string))
                if files.IsEmpty || List.exists isRoot files || List.forall inFolder files || (ctrl && shift) then DragDropEffects.None
                elif ctrl then DragDropEffects.Copy
                elif shift || sameDrive then DragDropEffects.Move
                else DragDropEffects.Copy
            // A source that allows only one of the two gets that one, unless a key asked otherwise.
            let other = if wanted=DragDropEffects.Move then DragDropEffects.Copy else DragDropEffects.Move
            if wanted=DragDropEffects.None then DragDropEffects.None
            elif allowed.HasFlag(wanted) then wanted
            elif not ctrl && not shift && allowed.HasFlag(other) then other
            else DragDropEffects.None
        with _ -> DragDropEffects.None
