namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms

module internal SwitchGroupIndicator =
    let size() = Dpi.scale 18
    let glyph (g:Graphics) (box:Rectangle) (ink:Color) =
        let state = g.Save()
        try
            g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
            g.TranslateTransform(float32 box.Left,float32 box.Top)
            g.ScaleTransform(float32 box.Width/16.0f,float32 box.Height/16.0f)
            use pen = new Pen(ink,1.1f)
            use outline = SettingsShapes.rounded (RectangleF(1.5f,2.5f,13.0f,11.0f)) 2.0f
            g.DrawPath(pen,outline)
            g.DrawLine(pen,1.5f,6.5f,14.5f,6.5f)
            g.DrawLine(pen,8.0f,2.5f,8.0f,6.5f)
        finally
            g.Restore(state)
    let draw g right top height =
        let side = size()
        glyph g (Rectangle(right-side,top+(height-side)/2,side,side)) (SettingsColors.current()).muted

type private ScopeIcon = TagColor of Color | GroupStrip of Bitmap option

/// The marker introduces a tag name or a strip of app icons.
type private ScopeLabel = {
    name:string
    icon:ScopeIcon
    side:int
    contentWidth:int }

module private ScopeHeader =
    let layout (measure:string -> int) available height compact (labels:(string * ScopeIcon) list) =
        let scale = Dpi.scale
        let gap = scale (if compact then 2 else 4)
        let spacing = scale (if compact then 6 else 11)
        let appSize = min height (scale (if compact then 14 else 16))
        let items =
            labels |> List.map(fun (name,icon) ->
                let side,content =
                    match icon with
                    | TagColor _ -> (if compact then 8 else 10),measure name
                    | GroupStrip strip ->
                        let width = strip |> Option.map(fun image -> if image.Height<=height then image.Width else appSize)
                                          |> Option.defaultValue 0
                        (if compact then 12 else 15),width
                {name=name;icon=icon;side=min height (scale side);contentWidth=content})
        let width item = item.side + (if item.contentWidth=0 then 0 else gap+item.contentWidth)
        let limit cap item =
            match item.icon with
            | TagColor _ -> {item with contentWidth=min item.contentWidth cap}
            | GroupStrip _ -> item
        let named items =
            let count = List.length items
            let fits cap = spacing*(count-1) + (items |> List.sumBy(limit cap >> width)) <= available
            // Short tag names keep their natural width. Share the rest between longer ones.
            let rec widest lo hi =
                if lo>=hi then lo else
                let mid = (lo+hi+1)/2
                if fits mid then widest mid hi else widest lo (mid-1)
            let minimum = scale (if count>1 then 42 else 20)
            let maximum = scale (if count>1 then 144 else 240)
            if fits maximum then Some(List.map (limit maximum) items)
            elif fits minimum then Some(List.map (limit (widest minimum maximum)) items)
            else None
        // Keep the group symbol with its first app, even when the hub has no room for names.
        let single = lazy (items |> List.map(fun item ->
            match item.icon with
            | GroupStrip _ -> {item with contentWidth=min appSize item.contentWidth}
            | TagColor _ -> item))
        let shown,between,suffix =
            match named items |> Option.orElseWith(fun () -> named single.Value) with
            | Some labels -> labels,spacing,""
            | None ->
                let markers = single.Value |> List.map (limit 0)
                let step = scale (if compact then 3 else 4)
                let full = (markers |> List.sumBy width)+step*(markers.Length-1)
                let ending = if full<=available then "" else "…"
                let rec take space rest =
                    match rest with
                    | i::more when width i<=space -> i::take (space-width i-step) more
                    | _ -> []
                take (available-measure ending) markers,step,ending
        let total = (shown |> List.sumBy width)+between*(max 0 (shown.Length-1))+measure suffix
        shown,between,gap,suffix,max 1 (min available total)

/// The header and window menu share a scope selector.
type SwitchTagBar(service:IWindowTags option, tag:WindowTag option) =
    let mutable labels = tag |> Option.map(fun t -> WindowTags.label t,ScopeDot t.tintColor) |> Option.toList
    let mutable selected = tag |> Option.map(fun t -> ScopeTag t.tagId) |> Option.toList
    let dots = Collections.Generic.Dictionary<IntPtr,Color list>()
    let changed = Event<unit>()
    let scopeRequested = Event<SwitchSource option>()
    let opening = Event<unit>()
    let requested = Event<unit -> unit>()
    let mutable bounds = Rectangle.Empty
    let mutable menu : ThemedContextMenu option = None
    let mutable queued = false
    let mutable closed = false
    let mutable captionCache : (struct (bool * int * int * int * Color * Color) * Bitmap) option = None
    let clearCaption() =
        captionCache |> Option.iter(fun (_,image) -> image.Dispose())
        captionCache <- None
    // A resize can repaint the header many times. Read each group's icons once per scope and DPI.
    let images = ResizeArray<Img>()
    let mutable prepared : (int * (string * ScopeIcon) list) option = None
    let clearHeader() =
        clearCaption()
        prepared <- None
        for image in images do image.bitmap.Dispose()
        images.Clear()
    let headerLabels() =
        let dpi = Dpi.value()
        match prepared with
        | Some (previous,items) when previous=dpi -> items
        | _ ->
            clearHeader()
            let items =
                labels |> List.map(function
                    | name,ScopeDot color -> name,TagColor color
                    | name,ScopeApps windows ->
                        let preview = GroupMenu.icons images windows |> Option.map(fun icon -> icon.bitmap)
                        name,GroupStrip preview)
            prepared <- Some(dpi,items)
            items
    // The wheel and Magic use transparent frames. Rasterize the menu text on
    // its opaque background once, so GDI keeps its normal hinting and alpha.
    let captionImage (context:Graphics) compact available height ink fill =
        let key = struct (compact,available,height,Dpi.value(),ink,fill)
        match captionCache with
        | Some (previous,image) when previous=key -> image
        | _ ->
            clearCaption()
            use font = ThemeMenuRenderer.menuFont()
            let flags = TextFormatFlags.SingleLine ||| TextFormatFlags.NoPrefix ||| TextFormatFlags.NoPadding
            // On .NET Framework the overload without a device context adds padding to every label.
            let measure (text:string) = TextRenderer.MeasureText(context,text,font,Size.Empty,flags).Width
            let items,spacing,gap,suffix,width = ScopeHeader.layout measure available height compact (headerLabels())
            let image = new Bitmap(width,height,Imaging.PixelFormat.Format24bppRgb)
            try
                use g = Graphics.FromImage image
                g.Clear fill
                let draw text x w =
                    if w>0 then
                        TextRenderer.DrawText(g,text,font,Rectangle(x,0,w,height),ink,fill,
                                              flags ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.EndEllipsis)
                let mutable x = 0
                for item in items do
                    if x>0 then x <- x+spacing
                    let box = Rectangle(x,(height-item.side)/2,item.side,item.side)
                    let left = box.Right+gap
                    match item.icon with
                    | TagColor color ->
                        TagDot.draw g fill 0.0 box color
                        draw item.name left item.contentWidth
                    | GroupStrip preview ->
                        SwitchGroupIndicator.glyph g box ink
                        preview |> Option.iter(fun strip ->
                            let h = min item.contentWidth strip.Height
                            let area = Rectangle(left,(height-h)/2,item.contentWidth,h)
                            if h=strip.Height then g.DrawImageUnscaledAndClipped(strip,area)
                            else g.DrawImage(strip,area,Rectangle(0,0,strip.Height,strip.Height),GraphicsUnit.Pixel))
                    x <- if item.contentWidth=0 then box.Right else left+item.contentWidth
                if suffix<>"" then draw suffix x (width-x)
                captionCache <- Some(key,image)
                image
            with _ ->
                image.Dispose()
                reraise()
    let openMenu (host:Control) (point:Point) (target:IntPtr option) extra =
        match service with
        | Some tags when not closed && menu.IsNone && not queued ->
            opening.Trigger()
            let images = ResizeArray<Img>()
            let item label image tick run =
                CmiRegular {text=label;image=image;flags=List2(if tick then [MenuFlags.MF_CHECKED] else [])
                            click=(fun () ->
                                queued <- false
                                if not closed then run())}
            let identity hwnd =
                let mutable pid = 0
                let thread = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
                pid,thread
            let original = target |> Option.map identity
            let mutable stamp = target |> Option.map WindowIdentity.stamp |> Option.defaultValue 0L
            let targets() =
                match target with
                | Some hwnd when WinUserApi.IsWindow hwnd && Some(identity hwnd)=original &&
                                 (stamp=0L || WindowIdentity.stamp hwnd=stamp) ->
                    if stamp=0L then stamp <- WindowIdentity.stamp hwnd
                    [hwnd]
                | _ -> []
            let run action = requested.Trigger(fun () -> tags.Run action)
            let chooseScope source =
                queued <- false
                if not closed then scopeRequested.Trigger source
            let items images =
                match target with
                | None -> TagMenu.scopes tags chooseScope images
                | Some hwnd ->
                    [ yield! TagMenu.membership tags images targets
                      yield CmiSeparator
                      yield item (tr Strings.Tags.manage.caption) None false (fun () -> run (ManageTags hwnd))
                      yield TagMenu.scopeMenuWith tags chooseScope
                      match extra with
                      | Some(label,close) ->
                          yield CmiSeparator
                          yield item label None false close
                      | None ->
                          match Commands.find "close-window" with
                          | Some cmd when cmd.enabled hwnd ->
                              yield CmiSeparator
                              yield item (tr Strings.Commands.closeWindow.caption) None false (fun () ->
                                  requested.Trigger(fun () ->
                                      if not (targets()).IsEmpty && cmd.enabled hwnd then cmd.run hwnd |> ignore))
                          | _ -> () ]
            try
                // The switcher does not activate its owner. WinForms can report a
                // focus change as soon as a child label opens the drop-down.
                let owner = host.FindForm()
                let foreground = WinUserApi.GetForegroundWindow()
                let owns hwnd = hwnd=foreground || hwnd=owner.Handle
                let build sources =
                    dots.Clear()
                    changed.Trigger()
                    List2(items sources)
                let popup = new ThemedContextMenu(List2(items images),(fun () -> Threading.Volatile.Write(&menu,None)),ownsForeground=owns,rebuild=build)
                if target.IsNone then popup.ToggleOn(host.Handle,fun p -> bounds.Contains(p.Point))
                popup.ItemClicked.Add(fun e -> queued <- not (popup.StaysOpen e.ClickedItem))
                Threading.Volatile.Write(&menu,Some popup)
                popup.Show(owner.Handle,point.X,point.Y)
            finally for image in images do image.bitmap.Dispose()
        | _ -> ()
    member _.DotsChanged = changed.Publish
    member _.Dots hwnd =
        match service with
        | Some tags when tags.Dots ->
            match dots.TryGetValue hwnd with
            | true,colors -> colors
            | _ ->
                let colors =
                    WindowTags.onWindow tags.Snapshot hwnd
                    |> List.filter(fun item -> selected<>[ScopeTag item.tagId])
                    |> List.truncate 3
                    |> List.map(fun item -> item.tintColor)
                dots.[hwnd] <- colors
                colors
        | _ -> []
    member _.HasScope = not selected.IsEmpty
    member _.SetScope(scope:SwitchSelection option) =
        clearHeader()
        selected <- scope |> Option.map(fun s -> s.sources) |> Option.defaultValue []
        labels <- scope |> Option.map(fun s -> s.labels) |> Option.defaultValue []
        dots.Clear()
        if selected.IsEmpty then bounds <- Rectangle.Empty
    member _.ScopeRequested = scopeRequested.Publish
    /// Keep the full group names available to screen readers.
    member _.Caption =
        match labels with
        | [] -> tr Strings.AppRules.allWindows
        | _ -> labels |> List.map fst |> String.concat ", "
    member _.Editing = Threading.Volatile.Read(&menu) |> Option.exists(fun popup -> popup.Editing)
    member _.Opening = opening.Publish
    member _.Requested = requested.Publish
    member _.Busy = menu.IsSome || queued
    member _.MenuOpen = Threading.Volatile.Read(&menu).IsSome
    member _.Menu = menu
    member _.Bounds = bounds
    member _.Hit point = service.IsSome && bounds.Contains(point:Point)
    member _.ClearBounds() = bounds <- Rectangle.Empty
    member _.Close() =
        closed <- true
        clearHeader()
        menu |> Option.iter(fun popup -> popup.Close())
    member _.MenuKey key =
        menu |> Option.iter(fun popup ->
            let root = popup :> ToolStrip
            let rec deepest (strip:ToolStrip) =
                strip.Items |> Seq.cast<ToolStripItem> |> Seq.tryPick(function
                    | :? ToolStripMenuItem as row when row.HasDropDownItems && row.DropDown.Visible -> Some(deepest row.DropDown)
                    | _ -> None) |> Option.defaultValue strip
            let menu = deepest root
            let selected =
                menu.Items |> Seq.cast<ToolStripItem> |> Seq.tryFind(fun item -> item.Selected)
            match key with
            | Keys.Escape | Keys.Left when menu<>root -> (menu :?> ToolStripDropDown).Close(ToolStripDropDownCloseReason.Keyboard)
            | Keys.Escape -> popup.Close(ToolStripDropDownCloseReason.Keyboard)
            | Keys.Enter | Keys.Space | Keys.Right ->
                match selected with
                | Some (:? ToolStripMenuItem as row) when row.HasDropDownItems ->
                    row.ShowDropDown()
                    let first = row.DropDown.GetNextItem(null,ArrowDirection.Down)
                    if not (isNull first) then first.Select()
                | Some item when item.Enabled && key<>Keys.Right ->
                    let stays = popup.StaysOpen item
                    item.PerformClick()
                    if not stays && popup.Visible then popup.Close(ToolStripDropDownCloseReason.ItemClicked)
                | _ -> ()
            | _ ->
                let direction = if key=Keys.Up then ArrowDirection.Up else ArrowDirection.Down
                let next = menu.GetNextItem(Option.toObj selected,direction)
                let mutable candidate = next
                let mutable remaining = menu.Items.Count
                while not (isNull candidate) && not candidate.Enabled && remaining>0 do
                    candidate <- menu.GetNextItem(candidate,direction)
                    remaining <- remaining-1
                if not (isNull candidate) && candidate.Enabled then candidate.Select())
    member _.Hold() = if service.IsSome then opening.Trigger()
    member _.Context(host,point,hwnd,extra) =
        if WinUserApi.IsWindow hwnd then openMenu host point (Some hwnd) extra
    member _.Open(host:Control) =
        match menu with
        | Some popup -> popup.Close(ToolStripDropDownCloseReason.AppClicked)
        | None -> openMenu host (host.PointToScreen(Point(bounds.Left,bounds.Bottom+Dpi.scale 3))) None None
    member _.Draw(g:Graphics,room:Rectangle) =
        let palette = SettingsColors.current()
        let compact = room.Width<Dpi.scale 170
        let pad = Dpi.scale (if compact then 5 else 8)
        let arrow = if service.IsSome then Dpi.scale 13 else 0
        let available = min room.Width (Dpi.scale 560)-2*pad-arrow
        let fill = if SystemInformation.HighContrast then SystemColors.Window else palette.hover
        let color = palette.text
        let inset = Dpi.scale 1
        if closed || labels.IsEmpty || available<=0 || room.Height<=2*inset then bounds <- Rectangle.Empty else
        let image = captionImage g compact available (room.Height-2*inset) color fill
        let width = 2*pad+image.Width+arrow
        let left = room.Left+(room.Width-width)/2
        bounds <- Rectangle(left,room.Top,width,room.Height)
        let state = g.Save()
        try
            g.SmoothingMode <- SmoothingMode.AntiAlias
            use background = new SolidBrush(fill)
            use shape = SettingsShapes.rounded (RectangleF.op_Implicit bounds) (float32(Dpi.scale 7))
            g.FillPath(background,shape)
            if SystemInformation.HighContrast then
                use edge = new Pen(SystemColors.WindowText,1.0f)
                g.DrawPath(edge,shape)
            let y = bounds.Top+bounds.Height/2
            g.DrawImageUnscaled(image,left+pad,bounds.Top+inset)
            if arrow>0 then
                let x = bounds.Right-pad-Dpi.scale 4
                let r = Dpi.scale 3
                use pen = new Pen(color,float32(Dpi.scaleF 1.15),LineJoin=LineJoin.Round)
                g.DrawLines(pen,[|Point(x-r,y-r/2);Point(x,y+r/2);Point(x+r,y-r/2)|])
        finally g.Restore state
