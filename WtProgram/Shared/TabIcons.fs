namespace Bemo
open System
open Bemo.Json
open System.Drawing
open System.Drawing.Imaging
open System.Windows.Forms

/// ApplicationFrameHost represents Windows apps collectively, as in App Rules.
module WindowsAppsIcon =
    let matches (path:string) = AppIdentity.key path = "APPLICATIONFRAMEHOST.EXE"
    let image side =
        let image = new Bitmap(side,side,PixelFormat.Format32bppArgb)
        use graphics = Graphics.FromImage image
        use brush = new SolidBrush(Color.FromArgb(0,120,212))
        let gap = max 1 (side/16)
        let square = (side-gap)/2
        for x,y in [0,0;square+gap,0;0,square+gap;square+gap,square+gap] do
            graphics.FillRectangle(brush,x,y,square,square)
        image

/// Shared file loading for tab and taskbar custom icons.
module TabIconChoices =
    let builtins = [
        "builtin:application",Strings.TabMenu.iconApplication,SystemIcons.Application
        "builtin:information",Strings.TabMenu.iconInformation,SystemIcons.Information
        "builtin:warning",Strings.TabMenu.iconWarning,SystemIcons.Warning
        "builtin:error",Strings.TabMenu.iconError,SystemIcons.Error
        "builtin:question",Strings.TabMenu.iconQuestion,SystemIcons.Question
        "builtin:shield",Strings.TabMenu.iconShield,SystemIcons.Shield ]
    let shell = [
        "builtin:windows-document",Strings.TabMenu.iconDocument,0u
        "builtin:windows-folder",Strings.TabMenu.iconFolder,3u
        "builtin:windows-drive",Strings.TabMenu.iconDrive,8u
        "builtin:windows-network",Strings.TabMenu.iconGlobe,13u
        "builtin:windows-printer",Strings.TabMenu.iconPrinter,16u
        "builtin:windows-recycle",Strings.TabMenu.iconRecycle,31u ]
    let windows =
        (builtins |> List.map(fun (key,label,_) -> key,label)) @ (shell |> List.map(fun (key,label,_) -> key,label))
    let common = [
        "builtin:star",Strings.TabMenu.iconStar,0xE734,Color.Goldenrod
        "builtin:heart",Strings.TabMenu.iconHeart,0xEB51,Color.Crimson
        "builtin:home",Strings.TabMenu.iconHome,0xE80F,Color.SeaGreen
        "builtin:folder",Strings.TabMenu.iconFolder,0xE838,Color.DarkOrange
        "builtin:note",Strings.TabMenu.iconNote,0xE70B,Color.SteelBlue
        "builtin:book",Strings.TabMenu.iconBook,0xE8F1,Color.Sienna
        "builtin:work",Strings.TabMenu.iconWork,0xE821,Color.SlateBlue
        "builtin:tools",Strings.TabMenu.iconTools,0xE90F,Color.SlateGray
        "builtin:music",Strings.TabMenu.iconMusic,0xEC4F,Color.DarkMagenta
        "builtin:game",Strings.TabMenu.iconGame,0xE7FC,Color.ForestGreen
        "builtin:globe",Strings.TabMenu.iconGlobe,0xE909,Color.Teal
        "builtin:coffee",Strings.TabMenu.iconCoffee,0xEC32,Color.Chocolate ]
    let recent (root:Bemo.Json.JObject) =
        match root.["recentTabIcons"] with
        | :? Bemo.Json.JArray as items ->
            items |> Seq.choose(fun item -> if item.Type=Bemo.Json.JTokenType.String then Some(item.Value<string>()) else None)
            |> Seq.filter(fun path -> not(String.IsNullOrWhiteSpace path)) |> Seq.distinctBy(fun path -> path.ToUpperInvariant()) |> Seq.truncate 10 |> Seq.toList
        | _ -> []
    let remember (path:string) root =
        if not(path.StartsWith("builtin:",StringComparison.Ordinal)) then
            let paths = path :: (recent root |> List.filter(fun saved -> not(String.Equals(saved,path,StringComparison.OrdinalIgnoreCase)))) |> List.truncate 10
            root.["recentTabIcons"] <- Bemo.Json.JArray(paths |> List.map(fun value -> Bemo.Json.JValue(value) :> Bemo.Json.JToken))
    let applications() =
        Services.program.appWindows.list |> List.choose(fun hwnd ->
            try
                let pid = OS().windowFromHwnd(hwnd).pid
                let path = pid.processPath
                if String.IsNullOrEmpty path then None else Some(path,if WindowsAppsIcon.matches path then tr Strings.AppRules.windowsApps else pid.appName)
            with _ -> None)
        |> List.distinctBy(fun (path,_) -> path.ToUpperInvariant()) |> List.sortBy snd

module CommonIconDrawing =
    let glyph key =
        TabIconChoices.common |> List.tryPick(fun (id,_,code,_) -> if id=key then Some code else None)
        |> Option.defaultValue 0xE734
    /// Fill enclosed areas of the system glyph without changing its outer silhouette.
    let drawAt (g:Graphics) (color:Color) key side =
        use source = new Bitmap(128,128,PixelFormat.Format32bppArgb)
        use ink = Graphics.FromImage source
        if UiFace.glyph ink (glyph key) (RectangleF(4.0f,4.0f,120.0f,120.0f)) color then
            let outside = Array.zeroCreate<bool> (128*128)
            let queue = Collections.Generic.Queue<int>()
            let visit x y =
                if x>=0 && y>=0 && x<128 && y<128 then
                    let index = y*128+x
                    if not outside.[index] && source.GetPixel(x,y).A<128uy then
                        outside.[index] <- true
                        queue.Enqueue index
            for n in 0..127 do
                visit n 0; visit n 127; visit 0 n; visit 127 n
            while queue.Count>0 do
                let index = queue.Dequeue()
                let x,y = index%128,index/128
                visit (x-1) y; visit (x+1) y; visit x (y-1); visit x (y+1)
            for y in 0..127 do
                for x in 0..127 do
                    if not outside.[y*128+x] then source.SetPixel(x,y,color)
            // Preserve the few interior cues that distinguish a controller and a globe.
            if key="builtin:game" || key="builtin:globe" then
                ink.CompositingMode <- Drawing2D.CompositingMode.SourceCopy
                use clear = new SolidBrush(Color.Transparent)
                if key="builtin:game" then
                    ink.FillRectangle(clear,30,47,10,34)
                    ink.FillRectangle(clear,18,59,34,10)
                    ink.FillEllipse(clear,84,45,13,13)
                    ink.FillEllipse(clear,99,65,13,13)
                else
                    use meridian = new Pen(Color.Transparent,7.0f)
                    ink.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
                    ink.DrawEllipse(meridian,42,12,44,104)
                    ink.FillRectangle(clear,12,60,104,8)
            let state = g.Save()
            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            g.DrawImage(source,Rectangle(0,0,side,side))
            g.Restore state
        else g.DrawIcon(SystemIcons.Application,Rectangle(0,0,side,side))
    let draw g color key = drawAt g color key 128

module GroupIconFile =
    /// Menu images arrive at different native sizes; normalize before WinForms measures rows.
    let menuBitmap side (icon:Icon) =
        let bitmap = new Bitmap(side,side,PixelFormat.Format32bppArgb)
        try
            use source = icon.ToBitmap()
            use graphics = Graphics.FromImage bitmap
            graphics.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            graphics.PixelOffsetMode <- Drawing2D.PixelOffsetMode.HighQuality
            graphics.DrawImage(source,Rectangle(0,0,side,side))
            bitmap
        with _ -> bitmap.Dispose(); reraise()

    let contrastColor (background:Color) (color:Color) =
        let luminance (value:Color) =
            let channel n = let v = float n/255.0 in if v<=0.04045 then v/12.92 else ((v+0.055)/1.055)**2.4
            0.2126*channel value.R+0.7152*channel value.G+0.0722*channel value.B
        let bg = luminance background
        let target = if bg<0.179 then 255 else 0
        [0..100] |> List.map(fun step ->
            let blend n = int(Math.Round(float n+(float target-float n)*float step/100.0))
            Color.FromArgb(blend color.R,blend color.G,blend color.B))
        |> List.find(fun value -> let fg = luminance value in (max bg fg+0.05)/(min bg fg+0.05)>=4.5)

    /// Keep the sidebar's glyphs, with each preset's hue adapted to the menu surface.
    let menuBitmapOn side icon path background =
        match TabIconChoices.common |> List.tryFind(fun (key,_,_,_) -> key=path) with
        | Some(_,_,_,color) ->
            let foreground = if SystemInformation.HighContrast then SystemColors.MenuText else contrastColor background color
            let bitmap = new Bitmap(side,side,PixelFormat.Format32bppArgb)
            try
                use graphics = Graphics.FromImage bitmap
                CommonIconDrawing.drawAt graphics foreground path side
                bitmap
            with _ -> bitmap.Dispose(); reraise()
        | None -> menuBitmap side icon

    let private pictures = set [".png";".jpg";".jpeg";".bmp";".gif"]
    /// An icon that owns its own copy of the bitmap's handle.
    let private fromBitmap (bitmap:Bitmap) =
        let handle = bitmap.GetHicon()
        try (Icon.FromHandle(handle).Clone() :?> Icon) finally WinUserApi.DestroyIcon(handle) |> ignore
    /// An .ico, a picture (square and whole, centred), or a program's or library's icon; None when
    /// the file is gone or unreadable.
    let load (path:string) : Icon option =
        try
            let builtin = TabIconChoices.builtins |> List.tryFind(fun (key,_,_) -> key=path)
            if builtin.IsSome then let _,_,icon = builtin.Value in Some(icon.Clone() :?> Icon)
            elif TabIconChoices.shell |> List.exists(fun (key,_,_) -> key=path) then
                let _,_,id = TabIconChoices.shell |> List.find(fun (key,_,_) -> key=path)
                AppIcons.GetStockIcon id |> Option.ofObj
            elif TabIconChoices.common |> List.exists(fun (key,_,_,_) -> key=path) then
                let _,_,_,color = TabIconChoices.common |> List.find(fun (key,_,_,_) -> key=path)
                use bitmap = new Bitmap(128,128,PixelFormat.Format32bppArgb)
                use graphics = Graphics.FromImage bitmap
                CommonIconDrawing.draw graphics color path
                Some(fromBitmap bitmap)
            elif WindowsAppsIcon.matches path then
                use bitmap = WindowsAppsIcon.image 64
                Some(fromBitmap bitmap)
            elif not (IO.File.Exists path) then None
            else
                match IO.Path.GetExtension(path).ToLowerInvariant() with
                | ".ico" -> Some(new Icon(path,Size(64,64)))
                | extension when pictures.Contains extension ->
                    use source = new Bitmap(path)
                    let side = 128
                    use square = new Bitmap(side,side,PixelFormat.Format32bppArgb)
                    do
                        use g = Graphics.FromImage(square)
                        g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
                        let scale = float side/float (max source.Width source.Height)
                        let width,height = max 1 (int(float source.Width*scale)),max 1 (int(float source.Height*scale))
                        g.DrawImage(source,Rectangle((side-width)/2,(side-height)/2,width,height))
                    Some(fromBitmap square)
                | _ ->
                    match AppIcons.GetFileIcon(path,64) with
                    | null -> Icon.ExtractAssociatedIcon(path) |> Option.ofObj
                    | bitmap ->
                        use shell = bitmap
                        Some(fromBitmap shell)
        with _ -> None

/// Weak keys let group-owned custom icons carry their borrowed app badge without extending either lifetime.
module TabIconImage =
    let private badges = Runtime.CompilerServices.ConditionalWeakTable<Icon,Icon>()
    let attach icon original = badges.Add(icon,original)
    let overhang icon side = if badges.TryGetValue(icon) |> fst then max 1 (side*3/13) else 0
    let draw (graphics:Graphics) (icon:Icon) (bounds:Rectangle) =
        graphics.DrawIcon(icon,bounds)
        match badges.TryGetValue icon with
        | true,original ->
            let side = max 1 (bounds.Width*10/13)
            let extra = overhang icon bounds.Width
            graphics.DrawIcon(original,Rectangle(bounds.Right+extra-side,bounds.Bottom+extra-side,side,side))
        | _ -> ()

/// Each group owns its custom icons; the original cache keeps ownership of app icons.
type TabIconCache() =
    let icons = Collections.Generic.Dictionary<IntPtr,string * Icon * Icon option>()
    member _.remove hwnd =
        match icons.TryGetValue hwnd with
        | true,(_,_,icon) -> icons.Remove hwnd |> ignore; icon |> Option.iter(fun owned -> owned.Dispose())
        | _ -> ()
    member this.get(hwnd,path:string option,original:Icon) =
        match path with
        | None -> this.remove hwnd; original
        | Some path ->
            match icons.TryGetValue hwnd with
            | true,(saved,source,icon) when saved=path && obj.ReferenceEquals(source,original) -> icon |> Option.defaultValue original
            | _ ->
                this.remove hwnd
                match GroupIconFile.load path with
                | None -> icons.[hwnd] <- path,original,None; original
                | Some custom ->
                    use custom = custom
                    let icon = custom.Clone() :?> Icon
                    TabIconImage.attach icon original
                    icons.[hwnd] <- path,original,Some icon
                    icon
    interface IDisposable with
        member _.Dispose() =
            for _,_,icon in icons.Values do icon |> Option.iter(fun owned -> owned.Dispose())
            icons.Clear()

module TabIconPicker =
    let chooseFor title owner apply =
        use dialog = new OpenFileDialog(Title=tr title,Filter=Localization.plain Strings.TabMenu.taskbarIconFiles,CheckFileExists=true)
        if dialog.ShowDialog(owner)=DialogResult.OK then
            match GroupIconFile.load dialog.FileName with
            | Some icon -> icon.Dispose(); apply (Some dialog.FileName)
            | None -> Alert.show AlertKind.Error (tr title) (tr Strings.TabMenu.invalidTabIcon)

    let choose owner apply = chooseFor Strings.TabMenu.changeTabIcon owner apply
