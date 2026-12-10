namespace Bemo
open System
open System.IO
open System.Reflection
open System.Windows.Forms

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

    /// The file system folder an Explorer window shows; None for any other window, and for
    /// views such as This PC or the Recycle Bin. Each window is matched by its handle first,
    /// so a view without a folder elsewhere cannot fail the search. A window holding several
    /// Explorer tabs answers with the tab on show.
    let getShellFolder (hwnd:IntPtr) =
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
                    if unbox<bool>(get self "IsFileSystem") then Some { path=string(get self "Path"); title=string(get folder "Title") }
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
                        |> Option.orElse (List.tryHead tabs)
                        |> Option.bind folderOf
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
