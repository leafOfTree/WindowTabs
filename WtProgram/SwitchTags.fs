namespace Bemo
open System
open System.Drawing
open System.Drawing.Drawing2D
open System.Windows.Forms

/// Keep a draft separate from the saved bindings. Changed titles and windows on
/// other desktops must not acquire manual assignments just by opening a picker.
type SwitchTagSelection(state:WindowTagState, existing:WindowTag option, handles:IntPtr list, first:IntPtr option) =
    let tag = existing |> Option.defaultWith(fun () -> WindowTags.nextTag state)
    let scope = {state with tags=[tag]}
    let identity hwnd =
        let mutable pid = 0
        let thread = WinUserApi.GetWindowThreadProcessId(hwnd,&pid)
        pid,thread,WindowIdentity.stamp hwnd
    let targets = handles |> List.map(fun hwnd -> hwnd,identity hwnd) |> List.toArray
    let original =
        if existing.IsNone then Set.empty else
        handles |> Seq.filter(fun hwnd -> not (WindowTags.onWindow scope hwnd).IsEmpty) |> Set.ofSeq
    let mutable selected =
        match first with
        | Some hwnd when List.contains hwnd handles -> original.Add hwnd
        | _ -> original
    member _.Tag = tag
    member _.Count = selected.Count
    member _.Contains index = index>=0 && index<targets.Length && selected.Contains(fst targets.[index])
    member _.Toggle index =
        if index>=0 && index<targets.Length then
            let hwnd,stamp = targets.[index]
            if WinUserApi.IsWindow hwnd && identity hwnd=stamp then
                selected <- if selected.Contains hwnd then selected.Remove hwnd else selected.Add hwnd
    member _.Action() =
        let live = targets |> Array.filter(fun (hwnd,stamp) -> WinUserApi.IsWindow hwnd && identity hwnd=stamp)
        if live.Length<>targets.Length then
            selected <- Set.intersect selected (live |> Seq.map fst |> Set.ofSeq)
        if selected.IsEmpty then None
        else
            let changes =
                [for hwnd,_ in live do
                    if selected.Contains hwnd<>original.Contains hwnd then yield hwnd,selected.Contains hwnd]
            Some(ApplyAltTabTag(tag,existing.IsNone,changes))

type SwitchTagRequest =
    | PickTagWindows of WindowTag option * IntPtr option
    | UseTagScope of string option
    | FinishTagSelection

/// One menu and hit target for the four switcher views. An ordinary menu opens
/// the scope. A window's context menu starts an editable selection instead.
type SwitchTagBar(service:IWindowTags option, current:WindowTag option, selection:SwitchTagSelection option) =
    let tag = match selection with Some draft -> Some draft.Tag | None -> current
    let title = tag |> Option.map WindowTags.label |> Option.defaultValue (tr Strings.AppRules.allWindows)
    let changed = Event<unit>()
    let opening = Event<unit>()
    let requested = Event<SwitchTagRequest>()
    let mutable bounds = Rectangle.Empty
    let mutable menu : ThemedContextMenu option = None
    let mutable queued = false
    let mutable closed = false
    let openMenu (host:Control) (point:Point) (target:IntPtr option) extra =
        match service with
        | Some tags when not closed && menu.IsNone && not queued ->
            opening.Trigger()
            let snapshot = tags.Snapshot
            let images = ResizeArray<Img>()
            let item label image tick run =
                CmiRegular {text=label;image=image;flags=List2(if tick then [MenuFlags.MF_CHECKED] else [])
                            click=(fun () ->
                                queued <- false
                                if not closed then run())}
            let choose next = requested.Trigger(PickTagWindows(next,target))
            let assigned =
                target |> Option.map(WindowTags.onWindow snapshot >> List.map(fun t -> t.tagId) >> Set.ofList)
            let items() =
                [ if target.IsNone then
                      yield item (tr Strings.AppRules.allWindows) None current.IsNone (fun () -> requested.Trigger(UseTagScope None))
                  for entry in snapshot.tags do
                      let checkedItem =
                          match assigned with
                          | Some ids -> ids.Contains entry.tagId
                          | None -> current |> Option.exists(fun t -> t.tagId=entry.tagId)
                      let pick() =
                          if target.IsSome then choose (Some entry)
                          else requested.Trigger(UseTagScope(Some entry.tagId))
                      yield item ((WindowTags.label entry).Replace("&","&&")) (TagDot.menuIcon images entry) checkedItem pick
                  if target.IsNone || not snapshot.tags.IsEmpty then yield CmiSeparator
                  if target.IsNone && current.IsSome then
                      yield item (tr Strings.Tags.chooseWindows) None false (fun () -> choose current)
                  yield item (tr Strings.Tags.create) None false (fun () -> choose None)
                  match extra with
                  | Some(label,close) ->
                      yield CmiSeparator
                      yield item label None false close
                  | None -> () ]
            try
                // The switcher does not activate its owner. WinForms can report a
                // focus change as soon as a child label opens the drop-down.
                let owner = host.FindForm()
                let foreground = WinUserApi.GetForegroundWindow()
                let owns hwnd = hwnd=foreground || hwnd=owner.Handle
                let popup = new ThemedContextMenu(List2(items()),(fun () -> Threading.Volatile.Write(&menu,None)),ownsForeground=owns)
                popup.ItemClicked.Add(fun _ -> queued <- true)
                Threading.Volatile.Write(&menu,Some popup)
                popup.Show(owner.Handle,point.X,point.Y)
            finally for image in images do image.bitmap.Dispose()
        | _ -> ()
    member _.Caption = title
    member _.Selecting = selection.IsSome
    member _.Opening = opening.Publish
    member _.Changed = changed.Publish
    member _.Requested = requested.Publish
    member _.Busy = menu.IsSome || queued
    member _.MenuOpen = Threading.Volatile.Read(&menu).IsSome
    member _.Menu = menu
    member _.Bounds = bounds
    member _.Hit point = service.IsSome && bounds.Contains(point:Point)
    member _.ClearBounds() = bounds <- Rectangle.Empty
    member _.Close() =
        closed <- true
        menu |> Option.iter(fun popup -> popup.Close())
    member _.MenuKey key =
        menu |> Option.iter(fun popup ->
            let selected =
                popup.Items |> Seq.cast<ToolStripItem> |> Seq.tryFind(fun item -> item.Selected)
            match key with
            | Keys.Escape -> popup.Close(ToolStripDropDownCloseReason.Keyboard)
            | Keys.Enter | Keys.Space ->
                selected |> Option.iter(fun item ->
                    item.PerformClick()
                    if popup.Visible then popup.Close(ToolStripDropDownCloseReason.ItemClicked))
            | _ ->
                let direction = if key=Keys.Up then ArrowDirection.Up else ArrowDirection.Down
                let next = popup.GetNextItem(Option.toObj selected,direction)
                if not (isNull next) then next.Select())
    member _.Toggle index =
        selection |> Option.iter(fun draft -> draft.Toggle index; changed.Trigger())
    member _.Hold() = if service.IsSome then opening.Trigger()
    member _.Context(host,point,hwnd,extra) =
        if selection.IsNone && WinUserApi.IsWindow hwnd then openMenu host point (Some hwnd) extra
    member _.Open(host:Control) =
        if selection.IsSome then
            requested.Trigger FinishTagSelection
            if not closed then changed.Trigger()
        else openMenu host (host.PointToScreen(Point(bounds.Left,bounds.Bottom+Dpi.scale 3))) None None
    member _.Selected index = selection |> Option.exists(fun draft -> draft.Contains index)
    member this.Swatch index = if this.Selected index then Some selection.Value.Tag.tintColor else None
    member this.Mark(g:Graphics,index,center:Point) =
        if this.Selected index then
            let d = Dpi.scale 14
            let box = Rectangle(center.X-d/2,center.Y-d/2,d,d)
            let surface = (SettingsColors.current()).surface
            use backing = new SolidBrush(surface)
            g.FillEllipse(backing,Rectangle.Inflate(box,Dpi.scale 2,Dpi.scale 2))
            TagDot.draw g surface 0.0 box selection.Value.Tag.tintColor
    member _.Draw(g:Graphics,room:Rectangle) =
        let palette = SettingsColors.current()
        let font = SettingsUi.font (SettingsUi.smallFamily()) 9.0f FontStyle.Regular
        let compact = room.Width<Dpi.scale 170
        let pad = Dpi.scale (if compact then 5 else 8)
        let gap,dot = Dpi.scale 5,Dpi.scale 10
        let leftSpace = if tag.IsSome then dot+gap else 0
        let arrow = if selection.IsNone && service.IsSome then Dpi.scale 13 else 0
        let available = max 0 (room.Width-2*pad-leftSpace-arrow)
        let measure (value:string) = int(ceil(g.MeasureString(value,font).Width))
        let label =
            match selection with
            | None -> title
            | Some draft ->
                let doneText = tr Strings.Tags.doneLabel+" ("+string draft.Count+")"
                let full = title+"   ·   "+doneText
                if compact || measure full>available then doneText else full
        let text = min available (measure label)
        let width = 2*pad+leftSpace+text+arrow
        let left = room.Left+(room.Width-width)/2
        bounds <- Rectangle(left,room.Top,width,room.Height)
        let state = g.Save()
        try
            g.SmoothingMode <- SmoothingMode.AntiAlias
            g.TextRenderingHint <- Drawing.Text.TextRenderingHint.AntiAliasGridFit
            let canFinish = selection |> Option.exists(fun draft -> draft.Count>0)
            let fill =
                if SystemInformation.HighContrast then SystemColors.Window
                elif canFinish then palette.selection
                else palette.hover
            use background = new SolidBrush(fill)
            use shape = SettingsShapes.rounded (RectangleF.op_Implicit bounds) (float32(Dpi.scale 7))
            g.FillPath(background,shape)
            if canFinish || SystemInformation.HighContrast then
                use edge = new Pen((if SystemInformation.HighContrast then SystemColors.WindowText else palette.accent),1.0f)
                g.DrawPath(edge,shape)
            let y = bounds.Top+bounds.Height/2
            tag |> Option.iter(fun t -> TagDot.draw g fill 0.0 (Rectangle(left+pad,y-dot/2,dot,dot)) t.tintColor)
            let color = if selection |> Option.exists(fun draft -> draft.Count=0) then palette.muted else palette.text
            if text>0 then
                use ink = new SolidBrush(color)
                use format = new StringFormat(Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap,LineAlignment=StringAlignment.Center)
                let rect = Rectangle(left+pad+leftSpace,bounds.Top,text,bounds.Height)
                g.DrawString(label,font,ink,RectangleF.op_Implicit rect,format)
            if arrow>0 then
                let x = bounds.Right-pad-Dpi.scale 4
                let r = Dpi.scale 3
                use pen = new Pen(color,float32(Dpi.scaleF 1.15),LineJoin=LineJoin.Round)
                g.DrawLines(pen,[|Point(x-r,y-r/2);Point(x,y+r/2);Point(x+r,y-r/2)|])
        finally g.Restore state
