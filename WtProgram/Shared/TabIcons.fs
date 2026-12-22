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

/// The caller owns the bitmap. Avoid Shell lookups on UNC paths.
module LaunchIcons =
    let file (path:string) size =
        let localFile = path.Length>=3 && Char.IsLetter(path.[0]) && path.[1]=':' &&
                        (path.[2]='\\' || path.[2]='/')
        if localFile || Shell.isLocation path || path.StartsWith(@"shell:AppsFolder\",StringComparison.OrdinalIgnoreCase) then
            AppIcons.GetFileIcon(path,size)
        else null

    let load path appId size =
        AppIcons.GetAppIcon(appId,size) |> Option.ofObj
        |> Option.orElseWith(fun () ->
            if WindowsAppsIcon.matches path then None else file path size |> Option.ofObj)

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
    let emojiPrefix = "builtin:emoji:"
    let isEmoji (path:string) = path.StartsWith(emojiPrefix,StringComparison.Ordinal)
    let private eligible (path:string) =
        not(String.IsNullOrWhiteSpace path) && (isEmoji path || not(path.StartsWith("builtin:",StringComparison.Ordinal)))
    // Glyphs such as A and a are distinct, unlike Windows file paths.
    let private recentKey (path:string) = if isEmoji path then path else path.ToUpperInvariant()
    let recent (root:Bemo.Json.JObject) =
        match root.["recentTabIcons"] with
        | :? Bemo.Json.JArray as items ->
            items |> Seq.choose(fun item -> if item.Type=Bemo.Json.JTokenType.String then Some(item.Value<string>()) else None)
            |> Seq.filter eligible |> Seq.distinctBy recentKey |> Seq.truncate 10 |> Seq.toList
        | _ -> []
    let remember (path:string) root =
        if eligible path then
            let paths = path :: recent root |> List.distinctBy recentKey |> List.truncate 10
            root.["recentTabIcons"] <- Bemo.Json.JArray(paths |> List.map(fun value -> Bemo.Json.JValue(value) :> Bemo.Json.JToken))
    let applications() =
        let seen = Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        Services.program.appWindows.list |> List.choose(fun hwnd ->
            try
                let pid = OS().windowFromHwnd(hwnd).pid
                let path = pid.processPath
                if String.IsNullOrEmpty path || not (seen.Add path) then None else Some(path,if WindowsAppsIcon.matches path then tr Strings.AppRules.windowsApps else pid.appName)
            with _ -> None)
        |> List.sortBy snd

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

module EmojiChoice =
    let prefix = TabIconChoices.emojiPrefix
    let favorites =
        [| "😀 😎 🥳 🤔 😂 🥰 🤩 😴 😇 🤖"
           "❤️ ⭐ ✨ 🔥 🎉 👍 👏 🙌 💪 👀"
           "📁 📂 📄 📝 📚 📌 📎 📅 📋 🗂️"
           "💻 🖥️ ⌨️ 🖱️ 📱 🔋 💾 💿 🖨️ 📷"
           "💬 ✉️ 📞 🔔 📢 🌐 🔗 🔍 🔑 🔒"
           "💼 🧰 🔧 ⚙️ 🔨 🛡️ 🧪 🔬 💡 🚀"
           "🎵 🎧 🎸 🎬 🎮 🎨 🖌️ 🧩 🎯 🏆"
           "🌍 ☀️ 🌙 🌈 🌱 🌻 🍀 🌊 ⛰️ 🏠"
           "🐱 🐶 🦊 🐼 🦋 ☕ 🍎 🍕 🎂 🎁"
           "✅ ❌ ⚠️ ❓ ⚡ ⏰ ⏳ 🛒 ✈️ 🚗" |]
        |> Array.collect(fun row -> row.Split(' '))
    /// StringInfo on .NET Framework splits skin tones and joined emoji into separate elements.
    let private emojiPrefix =
        let bmpPresentation = @"[\u231A\u231B\u23E9-\u23EC\u23F0\u23F3\u25FD\u25FE\u2614\u2615\u2648-\u2653\u267F\u2693\u26A1\u26AA\u26AB\u26BD\u26BE\u26C4\u26C5\u26CE\u26D4\u26EA\u26F2\u26F3\u26F5\u26FA\u26FD\u2705\u270A\u270B\u2728\u274C\u274E\u2753-\u2755\u2757\u2795-\u2797\u27B0\u27BF\u2B1B\u2B1C\u2B50\u2B55]"
        let pictograph = @"(?:[\uD83C-\uD83E][\uDC00-\uDFFF]|" + bmpPresentation + @"|[\u00A9\u00AE\u203C-\u3299](?=\uFE0F|\uD83C[\uDFFB-\uDFFF]))"
        let glyph = pictograph + @"\uFE0F?(?:\uD83C[\uDFFB-\uDFFF])?"
        let flag = @"(?:\uD83C[\uDDE6-\uDDFF]){2}"
        let subdivision = @"\uD83C\uDFF4(?:\uDB40[\uDC20-\uDC7E])+\uDB40\uDC7F"
        let keycap = @"[0-9#*]\uFE0F?\u20E3"
        Text.RegularExpressions.Regex(@"(?:"+flag+"|"+subdivision+"|"+keycap+"|"+glyph + @"(?:\u200D"+glyph + @")*)")

    let matches (text:string) =
        emojiPrefix.Matches(text) |> Seq.cast<Text.RegularExpressions.Match>
        |> Seq.filter(fun m -> Char.IsSurrogatePair(text,m.Index) || m.Length>1 ||
                               Globalization.CharUnicodeInfo.GetUnicodeCategory(text,m.Index)=Globalization.UnicodeCategory.OtherSymbol)
    let first (text:string) =
        if String.IsNullOrWhiteSpace text then None else
        let value = text.TrimStart()
        let category = Globalization.CharUnicodeInfo.GetUnicodeCategory(value,0)
        match category with
        | Globalization.UnicodeCategory.Control | Globalization.UnicodeCategory.Format
        | Globalization.UnicodeCategory.Surrogate -> None
        | _ ->
            let element = Globalization.StringInfo.GetNextTextElement(value)
            let candidate = emojiPrefix.Match(value)
            let emoji = if candidate.Index=0 then candidate.Value else ""
            let icon = if emoji.Length>element.Length then emoji else element
            if icon.Length<=64 then Some icon else None

    let valid text = first text = Some text

module GroupIconFile =
    let websiteFolder = IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WindowTabs","WebsiteIcons")
    let private labelPath (path:string) =
        IO.Path.Combine(IO.Path.GetDirectoryName(path),"Names",IO.Path.GetFileName(path)+".txt")

    /// Keep the most recently confirmed source for identical cached pixels.
    let recordName path name =
        try
            let file = labelPath path
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName file) |> ignore
            IO.File.WriteAllText(file,name)
        with :? IO.IOException | :? UnauthorizedAccessException -> ()

    let recentName folder (path:string) =
        let file = IO.Path.GetFileName path
        if path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) then IO.Path.GetFileNameWithoutExtension file
        elif not(String.Equals(IO.Path.GetDirectoryName path,folder,StringComparison.OrdinalIgnoreCase)) then file
        else
            try
                let label = labelPath path
                if not(IO.File.Exists label) then file else
                match IO.File.ReadAllText label with
                | "clipboard" -> tr Strings.TabMenu.pastedImage
                | "base64" -> tr Strings.TabMenu.customImage
                | name when name.StartsWith("name:",StringComparison.Ordinal) -> name.Substring(5)
                | _ -> file
            with :? IO.IOException | :? UnauthorizedAccessException -> file

    let recentItems root =
        TabIconChoices.recent root |> List.choose(fun path ->
            if TabIconChoices.isEmoji path then
                let glyph = path.Substring(EmojiChoice.prefix.Length)
                if EmojiChoice.valid glyph then Some(path,glyph) else None
            elif IO.File.Exists path then Some(path,recentName websiteFolder path)
            else None)

    let darkPath (path:string) = IO.Path.ChangeExtension(path,"dark.png")
    let private adaptiveWebsite (path:string) =
        path.StartsWith(websiteFolder,StringComparison.OrdinalIgnoreCase) &&
        path.EndsWith(".png",StringComparison.OrdinalIgnoreCase) && not (path.EndsWith(".fixed.png",StringComparison.OrdinalIgnoreCase)) &&
        String.Equals(IO.Path.GetDirectoryName(path),websiteFolder,StringComparison.OrdinalIgnoreCase)
    type private Ink = Title | Website of Color | Prepared
    let private glyphs = Runtime.CompilerServices.ConditionalWeakTable<Icon,Ink>()
    let isGlyph icon = glyphs.TryGetValue(icon) |> fst

    /// Ignore the faint antialiased fringe. A solid tile, shaded drawing or coloured logo keeps its pixels.
    let private websiteInk (image:Bitmap) =
        let step = max 1 (max image.Width image.Height / 64)
        let mutable light,dark,clear,count = 0,255,0,0
        let mutable solid = Color.Empty
        for y in 0..step..image.Height-1 do
            for x in 0..step..image.Width-1 do
                let p = image.GetPixel(x,y)
                count <- count+1
                if p.A<8uy then clear <- clear+1
                elif p.A>=48uy then
                    dark <- min dark (int (min p.R (min p.G p.B)))
                    light <- max light (int (max p.R (max p.G p.B)))
                    if p.A>solid.A then solid <- p
        if solid.A>=128uy && clear*20>=count && light-dark<=16 then Some solid else None

    /// A tab can have its own fill, independent of both the app and Windows themes.
    let glyphColor icon background text =
        match glyphs.TryGetValue icon with
        | true,Prepared -> Color.Empty
        | true,Website original when not SystemInformation.HighContrast ->
            if TextContrast.ratio original background>=TextContrast.minimum then Color.Empty
            elif Theme.darkBar background then Color.White else Color.Black
        | true,_ -> text
        | _ -> Color.Empty

    let drawIcon (graphics:Graphics) (icon:Icon) (bounds:Rectangle) (color:Color) =
        if color.IsEmpty then graphics.DrawIcon(icon,bounds)
        else
            use source = icon.ToBitmap()
            use attributes = new ImageAttributes()
            let matrix = ColorMatrix()
            matrix.Matrix00 <- 0.f
            matrix.Matrix11 <- 0.f
            matrix.Matrix22 <- 0.f
            matrix.Matrix40 <- float32 color.R/255.f
            matrix.Matrix41 <- float32 color.G/255.f
            matrix.Matrix42 <- float32 color.B/255.f
            attributes.SetColorMatrix(matrix)
            graphics.DrawImage(source,bounds,0,0,source.Width,source.Height,GraphicsUnit.Pixel,attributes)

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
        | None when isGlyph icon ->
            let bitmap = new Bitmap(side,side,PixelFormat.Format32bppArgb)
            try
                use graphics = Graphics.FromImage bitmap
                let text = if SystemInformation.HighContrast then SystemColors.MenuText elif Theme.darkBar background then Color.White else Color.Black
                let ink = glyphColor icon background text
                drawIcon graphics icon (Rectangle(0,0,side,side)) ink
                bitmap
            with _ -> bitmap.Dispose(); reraise()
        | None -> menuBitmap side icon

    let private pictures = set [".png";".jpg";".jpeg";".bmp";".gif"]
    /// An icon that owns its own copy of the bitmap's handle.
    let fromBitmap (bitmap:Bitmap) =
        let handle = bitmap.GetHicon()
        try (Icon.FromHandle(handle).Clone() :?> Icon) finally WinUserApi.DestroyIcon(handle) |> ignore

    let picture (source:Bitmap) =
        let side = 128
        use square = new Bitmap(side,side,PixelFormat.Format32bppArgb)
        do
            use g = Graphics.FromImage(square)
            g.InterpolationMode <- Drawing2D.InterpolationMode.HighQualityBicubic
            let scale = float side/float (max source.Width source.Height)
            let width,height = max 1 (int(float source.Width*scale)),max 1 (int(float source.Height*scale))
            g.DrawImage(source,Rectangle((side-width)/2,(side-height)/2,width,height))
        fromBitmap square

    let websitePicture (source:Bitmap) =
        let ink = websiteInk source
        let icon = picture source
        ink |> Option.iter(fun color -> glyphs.Add(icon,Website color))
        icon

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
            elif path.StartsWith(EmojiChoice.prefix,StringComparison.Ordinal) then
                let emoji = path.Substring(EmojiChoice.prefix.Length)
                if not (EmojiChoice.valid emoji) then None else
                use bitmap = Bemo.Win32.Forms.EmojiBitmap.Render(emoji,128)
                // Font line metrics leave uneven transparent margins around different glyphs.
                let mutable singleInk = true
                let mutable left,top,right,bottom = bitmap.Width,bitmap.Height,-1,-1
                for y in 0..bitmap.Height-1 do
                    for x in 0..bitmap.Width-1 do
                        let pixel = bitmap.GetPixel(x,y)
                        if pixel.A>0uy then
                            if pixel.R<>pixel.G || pixel.G<>pixel.B || pixel.R>80uy then singleInk <- false
                            left <- min left x
                            right <- max right x
                            top <- min top y
                            bottom <- max bottom y
                if right<left then None else
                let ink = Rectangle.FromLTRB(left,top,right+1,bottom+1)
                let side = max ink.Width ink.Height + 2
                use square = new Bitmap(side,side,PixelFormat.Format32bppArgb)
                use g = Graphics.FromImage square
                g.DrawImage(bitmap,Rectangle((side-ink.Width)/2,(side-ink.Height)/2,ink.Width,ink.Height),ink,GraphicsUnit.Pixel)
                let icon = fromBitmap square
                if singleInk then glyphs.Add(icon,Title)
                Some icon
            elif WindowsAppsIcon.matches path then
                use bitmap = WindowsAppsIcon.image 64
                Some(fromBitmap bitmap)
            elif not (IO.File.Exists path) then None
            else
                match IO.Path.GetExtension(path).ToLowerInvariant() with
                | ".ico" -> Some(new Icon(path,Size(64,64)))
                | extension when pictures.Contains extension ->
                    use source = new Bitmap(path)
                    if adaptiveWebsite path then
                        Some(websitePicture source)
                    else Some(picture source)
                | _ ->
                    match AppIcons.GetFileIcon(path,64) with
                    | null -> Icon.ExtractAssociatedIcon(path) |> Option.ofObj
                    | bitmap ->
                        use shell = bitmap
                        Some(fromBitmap shell)
        with _ -> None

    let loadDark path = if adaptiveWebsite path then load (darkPath path) else None

    let loadOn background path =
        if Theme.darkBar background then loadDark path |> Option.orElseWith(fun () -> load path)
        else load path

    let private tinted (icon:Icon) ink =
        use bitmap = new Bitmap(icon.Width,icon.Height,PixelFormat.Format32bppArgb)
        using (Graphics.FromImage bitmap) (fun graphics ->
            drawIcon graphics icon (Rectangle(0,0,bitmap.Width,bitmap.Height)) ink)
        fromBitmap bitmap

    /// Consume the loaded icon. Only a single neutral website mark needs generated variants.
    let prepareVariants icon dark =
        match dark,glyphs.TryGetValue icon with
        | None,(true,Website _) ->
            use source = icon
            let prepare color =
                let result = tinted source color
                glyphs.Add(result,Prepared)
                result
            let light = prepare Color.Black
            try light,Some(prepare Color.White)
            with _ -> light.Dispose(); reraise()
        | _ -> icon,dark

    /// The shell and switcher need the final pixels in the icon itself.
    let forSurface background (icon:Icon) =
        let ink = glyphColor icon background SystemColors.WindowText
        if ink.IsEmpty then icon.Clone() :?> Icon else tinted icon ink

    let loadPicture background path =
        if not (adaptiveWebsite path) then load path else
        let surface = background()
        loadOn surface path |> Option.map(fun icon ->
            use icon = icon
            forSurface surface icon)

/// Weak keys let group-owned custom icons carry their borrowed app badge without extending either lifetime.
module TabIconImage =
    let private layouts = Runtime.CompilerServices.ConditionalWeakTable<Icon,Icon * TabIconLayout * Icon option>()
    let attach icon original layout dark =
        layouts.Add(icon,(original,layout,dark))
        dark |> Option.iter(fun other -> layouts.Add(other,(original,layout,None)))
    let onBackground icon background =
        match layouts.TryGetValue icon with
        | true,(_,_,Some dark) when Theme.darkBar background -> dark
        | _ -> icon
    let dispose icon =
        match layouts.TryGetValue icon with
        | true,(_,_,Some dark) -> dark.Dispose()
        | _ -> ()
        icon.Dispose()
    let original icon =
        match layouts.TryGetValue icon with
        | true,(source,_,_) -> Some source
        | _ -> None
    let projection side = max 1 (side*3/13)
    let overhang icon side =
        match layouts.TryGetValue icon with
        | true,(_,layout,_) when layout<>TabIconLayout.CustomOnly -> projection side
        | _ -> 0
    let private drawIcon = GroupIconFile.drawIcon
    let drawLayout graphics icon original layout (bounds:Rectangle) color =
        if layout=TabIconLayout.CustomOnly then drawIcon graphics icon bounds color else
        let side = max 1 (bounds.Width/2)
        let extra = projection bounds.Width
        let badge = Rectangle(bounds.Right+extra-side,bounds.Bottom+extra-side,side,side)
        if layout=TabIconLayout.OriginalMain then
            drawIcon graphics original bounds Color.Empty
            drawIcon graphics icon badge color
        else
            drawIcon graphics icon bounds color
            drawIcon graphics original badge Color.Empty

    let drawWithColor graphics icon bounds color =
        match layouts.TryGetValue icon with
        | true,(source,layout,_) -> drawLayout graphics icon source layout bounds color
        | _ -> drawIcon graphics icon bounds color

    let draw graphics icon bounds = drawWithColor graphics icon bounds Color.Empty

/// Each group owns its custom icons; the original cache keeps ownership of app icons.
type TabIconCache() =
    let icons = Collections.Generic.Dictionary<IntPtr,string * TabIconLayout * Icon * Icon option>()
    member _.remove hwnd =
        match icons.TryGetValue hwnd with
        | true,(_,_,_,icon) -> icons.Remove hwnd |> ignore; icon |> Option.iter TabIconImage.dispose
        | _ -> ()
    member this.get(hwnd,path:string option,original:Icon,?layout:TabIconLayout) =
        let layout = defaultArg layout TabIconLayout.CustomMain
        match path with
        | None -> this.remove hwnd; original
        | Some path ->
            match icons.TryGetValue hwnd with
            | true,(saved,mode,source,icon) when saved=path && mode=layout && obj.ReferenceEquals(source,original) -> icon |> Option.defaultValue original
            | _ ->
                this.remove hwnd
                match GroupIconFile.load path with
                | None -> icons.[hwnd] <- path,layout,original,None; original
                | Some icon ->
                    let icon,dark = GroupIconFile.prepareVariants icon (GroupIconFile.loadDark path)
                    TabIconImage.attach icon original layout dark
                    icons.[hwnd] <- path,layout,original,Some icon
                    icon
    interface IDisposable with
        member _.Dispose() =
            for _,_,_,icon in icons.Values do icon |> Option.iter TabIconImage.dispose
            icons.Clear()

type IEmojiPicker =
    abstract Choose: IWin32Window * (string -> unit) * ICellOutput<List2<IntPtr>> option -> unit

type IWebsiteIconPicker =
    abstract Choose: (string -> unit) -> unit

module TabIconPicker =
    let chooseWebsite apply =
        Services.tryGet<IWebsiteIconPicker>()
        |> Option.iter(fun picker -> picker.Choose(Some >> apply))

    let chooseEmoji owner apply tabs =
        Services.tryGet<IEmojiPicker>() |> Option.iter(fun picker ->
            picker.Choose(owner,(fun emoji -> apply (Some (EmojiChoice.prefix+emoji))),tabs))

    let chooseFor title owner apply =
        use dialog = new OpenFileDialog(Title=tr title,Filter=Localization.plain Strings.TabMenu.taskbarIconFiles,CheckFileExists=true)
        if dialog.ShowDialog(owner)=DialogResult.OK then
            match GroupIconFile.load dialog.FileName with
            | Some icon -> icon.Dispose(); apply (Some dialog.FileName)
            | None -> Alert.show AlertKind.Error (tr title) (tr Strings.TabMenu.invalidTabIcon)

    let choose owner apply = chooseFor Strings.TabMenu.changeTabIcon owner apply
