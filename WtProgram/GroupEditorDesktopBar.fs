namespace Bemo
open System
open System.Drawing
open System.Windows.Forms

/// Give each row a chance before a single large group fills the strip.
module EditorDesktopIcons =
    let private sample appOf iconOf (groups:GroupDraft list) loose =
        let seen = Collections.Generic.HashSet<string>()
        let take hwnd =
            iconOf hwnd |> Option.filter(fun _ ->
                let app = appOf hwnd
                seen.Add(if app="" then string hwnd else app))
        let apps = seq {
            for group in groups do yield! List.tryPick take group.tabs |> Option.toList
            for group in groups do yield! Seq.choose take group.tabs
            yield! Seq.choose take loose }
        // One extra app is enough to decide whether to show the ellipsis.
        let sample = apps |> Seq.truncate 4 |> Seq.toList
        List.truncate 3 sample,sample.Length>3

    let collect appOf iconOf (page:DesktopDraft) = sample appOf iconOf page.groups page.loose
    let forDrag appOf iconOf tabs = sample appOf iconOf [] tabs |> fst

/// Show why a desktop cannot accept a drop instead of treating it as empty space.
type EditorDesktopTarget = { desktopId:Guid; refusal:string option }

type private EditorDesktopBadge = {
    grouped: bool
    number: string
    description: string }

/// Keep the full name available to screen readers even when the label is clipped.
type private EditorDesktopButton(id:Guid,number:int,original:string,body:Font,hint:Font) as this =
    inherit RadioButton()
    let scale = Dpi.scale
    let mutable over = false
    let mutable drop : EditorDesktopTarget option = None
    let mutable badge : EditorDesktopBadge option = None
    let mutable pickedWithMouse = false
    let mutable applications : Image list * bool = [],false
    let mutable visibleDesktop = false
    let mutable focusing = false
    /// Two overlapping frames for groups, one window with a title bar for loose windows.
    let drawCountIcon (g:Graphics) (box:Rectangle) grouped (color:Color) =
        let stroke = max 1 (scale 1)
        let x,y = box.Left+stroke/2,box.Top+stroke/2
        let w,h = box.Width-stroke,box.Height-stroke
        let d = scale 3
        let smoothing = g.SmoothingMode
        g.SmoothingMode <- Drawing2D.SmoothingMode.None
        use pen = new Pen(color,float32 stroke)
        if grouped then
            g.DrawLines(pen,[|Point(x+d,y+d);Point(x+d,y);Point(x+w,y);Point(x+w,y+h-d);Point(x+w-d,y+h-d)|])
            g.DrawRectangle(pen,x,y+d,w-d,h-d)
        else
            g.DrawRectangle(pen,x,y,w,h)
            g.DrawLine(pen,x,y+d,x+w,y+d)
        g.SmoothingMode <- smoothing
    do
        this.AutoSize <- false
        this.AutoCheck <- false
        this.TabStop <- false
        this.Appearance <- Appearance.Button
        this.FlatStyle <- FlatStyle.Flat
        this.UseMnemonic <- false
        this.Name <- "Desktop-" + id.ToString("N")
        this.AccessibleRole <- AccessibleRole.PageTab
        this.AccessibleDescription <- tr Strings.GroupEditor.emptyDesktop
        this.SetStyle(ControlStyles.UserPaint ||| ControlStyles.OptimizedDoubleBuffer ||| ControlStyles.AllPaintingInWmPaint ||| ControlStyles.StandardDoubleClick,true)

    member val Original = original with get,set
    member val Number = number with get,set
    member val Editing = false with get,set
    member _.Title =
        if String.IsNullOrWhiteSpace this.Original then tr (Strings.TabSearch.desktop this.Number) else this.Original

    member _.UpdateState(selected,visible,count,sample,aim) =
        if this.Checked<>selected || visibleDesktop<>visible || badge<>count || applications<>sample || drop<>aim then
            if visibleDesktop<>visible || badge<>count then
                visibleDesktop <- visible
                badge <- count
                let description = match badge with Some b -> b.description | None -> tr Strings.GroupEditor.emptyDesktop
                this.AccessibleDescription <- if visible then tr Strings.GroupEditor.currentDesktop + " · " + description else description
            this.Checked <- selected
            this.TabStop <- selected
            applications <- sample
            drop <- aim
            this.Invalidate()

    // RadioButton.OnEnter raises Click when focus moves from another button.
    // Keyboard browsing must not move the editor between Windows desktops.
    override this.OnEnter(e) =
        focusing <- true
        try base.OnEnter(e)
        finally focusing <- false
    override this.OnClick(e) = if not focusing then base.OnClick(e)
    override this.OnMouseDown(e) =
        pickedWithMouse <- true
        base.OnMouseDown(e)
        this.Invalidate()
    override this.OnLostFocus(e) =
        pickedWithMouse <- false
        base.OnLostFocus(e)
    override this.OnKeyDown(e) =
        pickedWithMouse <- false
        base.OnKeyDown(e)
        this.Invalidate()
    override this.OnMouseEnter(e) = base.OnMouseEnter(e); over <- true; this.Invalidate()
    override this.OnMouseLeave(e) = base.OnMouseLeave(e); over <- false; this.Invalidate()
    override this.OnPaint(e) =
        let p = SettingsColors.current()
        let g = e.Graphics
        let w,h = this.Width,this.Height
        let selected = this.Checked
        let contrast = SystemInformation.HighContrast
        let blocked = drop |> Option.exists(fun target -> target.refusal.IsSome)
        let strong = (drop.IsSome && not blocked) || (selected && contrast)
        let idle = if contrast then p.background else Theme.blend 0.06 p.text p.background
        let bg =
            if this.Editing then p.surface
            elif strong then p.accent
            elif contrast then (if over then p.hover else idle)
            elif blocked then Theme.blend 0.13 p.error idle
            elif selected then Theme.blend 0.15 p.accent p.selection
            elif over then Theme.blend 0.055 p.text idle
            else idle
        let fg = if strong then p.onAccent elif selected then p.accentText else p.text
        g.Clear(p.background)
        g.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        use shape = SettingsShapes.rounded (RectangleF(0.f,0.f,float32 w,float32 h)) (float32 (scale 6))
        use fill = new SolidBrush(bg)
        g.FillPath(fill,shape)
        if blocked || (contrast && not selected) then
            let stroke = float32 (scale (if drop.IsSome then 2 else 1))
            let inset = stroke/2.f
            use outline = SettingsShapes.rounded (RectangleF(inset,inset,float32 w-stroke,float32 h-stroke)) (float32 (scale 6)-inset)
            use pen = new Pen((if blocked then p.error elif strong then p.onAccent else p.border),stroke)
            g.DrawPath(pen,outline)
        if not this.Editing then
            let flags = TextFormatFlags.SingleLine ||| TextFormatFlags.VerticalCenter ||| TextFormatFlags.NoPadding ||| TextFormatFlags.NoPrefix
            let textLeft = scale 11
            let contentRight =
                match badge with
                | None -> w-textLeft
                | Some count ->
                    let pad,gap = scale 5,scale 3
                    let icon = Size(scale 12,scale 10)
                    let digits = TextRenderer.MeasureText(g,count.number,hint,Size.Empty,flags).Width
                    let width = min (w/2) (2*pad+icon.Width+gap+digits)
                    let r = Rectangle(w-width-scale 9,(h-scale 18)/2,width,scale 18)
                    if not contrast then
                        let color = if strong then p.onAccent elif selected then p.accent else p.muted
                        use bubble = SettingsShapes.rounded (RectangleF.op_Implicit r) (float32 r.Height/2.f)
                        use tint = new SolidBrush(Color.FromArgb(26,color))
                        g.FillPath(tint,bubble)
                    let ink = if strong then p.onAccent elif selected then p.accentText else p.muted
                    let glyph = Rectangle(r.X+pad,(h-icon.Height)/2,icon.Width,icon.Height)
                    drawCountIcon g glyph count.grouped ink
                    let label = Rectangle.FromLTRB(glyph.Right+gap,r.Top,r.Right-pad,r.Bottom)
                    TextRenderer.DrawText(g,count.number,hint,label,ink,
                                          flags ||| TextFormatFlags.HorizontalCenter ||| TextFormatFlags.EndEllipsis)
                    r.Left-scale 6
            // Keep the name legible as the bar narrows. Drop icons before clipping it.
            let room = contentRight-textLeft
            let size,pitch = scale 16,scale 18
            let nameWidth = TextRenderer.MeasureText(g,this.Text,body,Size(Int32.MaxValue,Int32.MaxValue),flags).Width+scale 3
            let icons,more = applications
            let fit space = min icons.Length (max 0 ((space-min nameWidth (scale 66)-scale 4+pitch-size)/pitch))
            let extra = if more || fit room<icons.Length then scale 13 else 0
            let shown = fit (room-extra)
            let textWidth = if shown=0 then room else room-(shown-1)*pitch-size-extra-scale 4
            TextRenderer.DrawText(g,this.Text,body,Rectangle(textLeft,0,max 1 textWidth,h),fg,bg,flags ||| TextFormatFlags.EndEllipsis)
            for i in 0..shown-1 do
                let x = contentRight-extra-size-(shown-1-i)*pitch
                g.DrawImage(icons.[i],Rectangle(x,(h-size)/2,size,size))
            if shown>0 && extra>0 then
                use ink = new SolidBrush(if strong then p.onAccent else p.muted)
                let dot = scale 2
                for i in 0..2 do
                    g.FillEllipse(ink,contentRight-scale (10-4*i),(h-dot)/2,dot,dot)
        let keyboard = this.Focused && this.ShowFocusCues && (not pickedWithMouse || SystemInformation.HighContrast)
        if keyboard then
            SettingsShapes.drawFocusRing g (RectangleF.op_Implicit this.ClientRectangle) (float32 (scale 6)) p
        if visibleDesktop || this.Editing then
            use accent = new SolidBrush(if strong && not this.Editing then p.onAccent else p.accent)
            g.FillRectangle(accent,scale 10,h-scale (if keyboard then 5 else 2),w-scale 20,scale 2)

/// Draw the chevron at a fixed logical size, independent of the UI font's punctuation.
type private EditorDesktopArrow(step:int) =
    inherit SettingsActionButton()
    override this.OnPaint(e) =
        base.OnPaint(e)
        let p = SettingsColors.current()
        let ink =
            if not this.Enabled then p.disabledText
            elif this.IsPressed && SystemInformation.HighContrast then SystemColors.HighlightText
            elif this.IsPressed then p.muted else p.text
        let x,y = float32(this.Width-1)/2.f,float32(this.Height-1)/2.f
        let arm = float32 (Dpi.scaleF 6.0)
        let dx = float32 step*arm/2.f
        use pen = new Pen(ink,float32 (Dpi.scaleF 1.8))
        pen.StartCap <- Drawing2D.LineCap.Round
        pen.EndCap <- Drawing2D.LineCap.Round
        pen.LineJoin <- Drawing2D.LineJoin.Round
        e.Graphics.SmoothingMode <- Drawing2D.SmoothingMode.AntiAlias
        e.Graphics.DrawLines(pen,[|PointF(x-dx,y-arm);PointF(x+dx,y);PointF(x-dx,y+arm)|])

/// The bar stays fixed under the toolbar while group rows scroll beneath it.
type EditorDesktopBar(desktops:EditorDesktops,body:Font,hint:Font,canRename:bool,canManage:bool) as this =
    inherit Panel()
    let scale = Dpi.scale
    let leading = scale 32
    let mutable items : (Guid * EditorDesktopButton) list = []
    let chosen = Event<Guid>()
    let pressed = Event<Guid>()
    let released = Event<Guid>()
    let rename = Event<Guid * string * string>()
    let context = Event<Guid * Point>()
    let plus = CustomIcon(fun g r color ->
        use pen = new Pen(color,float32 (max 1 (scale 1)))
        let x,y = r.Left+r.Width/2,r.Top+r.Height/2
        let d = scale 6
        g.DrawLine(pen,x-d,y,x+d,y)
        g.DrawLine(pen,x,y-d,x,y+d))
    let add = new SettingsIconButton(plus,tr Strings.GroupEditor.addDesktop,showTip=false,Name="AddDesktop",Visible=canManage)
    let nameBox = new TextBox(Name="DesktopName",Visible=false,BorderStyle=BorderStyle.None,Font=body,
                              AccessibleName=tr Strings.GroupEditor.renameDesktop,
                              AccessibleDescription=tr Strings.GroupEditor.renameDesktopHint)
    let mutable editing : (Guid * EditorDesktopButton) option = None
    let mutable pending = false
    let mutable active = desktops.visible
    let mutable visible = desktops.visible
    let mutable first = 0
    let mutable capacity = 0
    let mutable wheelRest = 0
    let mutable lastWheel = 0
    let mutable contents = Map.empty<Guid,DesktopDraft * EditorDesktopBadge option * (Image list * bool)>
    let mutable target : EditorDesktopTarget option = None
    let labels() =
        let counts = items |> List.countBy(fun (_,b) -> b.Title) |> Map.ofList
        for i,(_,b) in List.indexed items do
            let name = b.Title
            b.Text <- if counts.[name]>1 then sprintf "%s (%d)" name (i+1) else name
            b.AccessibleName <- b.Text
    let positionName() =
        editing |> Option.iter(fun (_,b) ->
            let height = nameBox.PreferredHeight
            nameBox.Bounds <- Rectangle(scale 10,(b.Height-height)/2,max 1 (b.Width-scale 20),height))
    let finishName commit focus =
        editing |> Option.iter(fun (id,b) ->
            editing <- None
            b.Editing <- false
            if focus then b.Focus() |> ignore
            nameBox.Hide()
            b.Invalidate()
            let name = nameBox.Text.Trim()
            if commit && name<>"" && name<>b.Title then
                pending <- true
                rename.Trigger(id,b.Original,name))
    let edit id (b:EditorDesktopButton) =
        if canRename && not pending && editing.IsNone && b.Visible then
            let p = SettingsColors.current()
            editing <- Some(id,b)
            b.Editing <- true
            b.Invalidate()
            // Keep the native edit control above the button even during a complete repaint.
            b.Controls.Add nameBox
            nameBox.BackColor <- p.surface
            nameBox.ForeColor <- p.text
            nameBox.Text <- b.Title
            positionName()
            nameBox.Show()
            nameBox.Focus() |> ignore
            nameBox.SelectAll()
    let scrollBy steps =
        let next = max 0 (min (items.Length-capacity) (first+steps))
        if next=first then false else
        first <- next
        this.Arrange(false)
        true
    let arrow step =
        let b = new EditorDesktopArrow(step,TabStop=false,Name=(if step<0 then "PreviousDesktops" else "NextDesktops"))
        b.AccessibleName <- tr (if step<0 then Strings.GroupEditor.previousDesktops else Strings.GroupEditor.nextDesktops)
        b.Click.Add(fun _ -> wheelRest <- 0; scrollBy step |> ignore)
        b
    let left,right = arrow -1,arrow 1
    let makeButton id number title =
        let b = new EditorDesktopButton(id,number,title,body,hint)
        b.Click.Add(fun _ -> if editing.IsNone then chosen.Trigger id)
        b.MouseDown.Add(fun e ->
            if e.Button=MouseButtons.Left then
                if e.Clicks=2 then edit id b
                elif editing.IsNone then pressed.Trigger id)
        b.MouseCaptureChanged.Add(fun _ -> if not b.Capture then released.Trigger id)
        if canManage || canRename then
            b.MouseUp.Add(fun e ->
                if e.Button=MouseButtons.Right && b.ClientRectangle.Contains e.Location then
                    context.Trigger(id,b.PointToScreen e.Location))
            b.KeyDown.Add(fun e ->
                if e.KeyData=Keys.Apps || e.KeyData=(Keys.Shift ||| Keys.F10) then
                    e.Handled <- true
                    context.Trigger(id,b.PointToScreen(Point(0,b.Height))))
        this.Controls.Add b
        b
    let setTabs tabs =
        finishName false false
        let prior = Map.ofList items
        items <- tabs |> List.mapi(fun i (id,title) ->
            let button =
                match prior.TryFind id with
                | None -> makeButton id (i+1) title
                | Some b ->
                    b.Number <- i+1
                    b.Original <- title
                    b
            id,button)
        for KeyValue(id,b) in prior do
            if not (items |> List.exists(fun (key,_) -> key=id)) then
                if nameBox.Parent=b then this.Controls.Add nameBox
                b.Dispose()
        labels()
        add.Enabled <- items.Length<256
        capacity <- 0
        wheelRest <- 0
    let update() =
        for id,b in items do
            match contents.TryFind id with
            | Some(_,count,icons) -> b.UpdateState((id=active),(id=visible),count,icons,target |> Option.filter(fun t -> t.desktopId=id))
            | None -> ()
    do
        this.Height <- scale 38
        this.BackColor <- (SettingsColors.current()).background
        this.AccessibleRole <- AccessibleRole.PageTabList
        this.Controls.AddRange [|left;right;nameBox;add|]
        // A shell switch can briefly deactivate the whole editor without moving the caret.
        nameBox.Leave.Add(fun _ -> finishName false false)
        setTabs desktops.tabs

    // The monitor labels the whole strip. It never moves with selection or takes a drop.
    override this.OnPaint(e) =
        base.OnPaint(e)
        let p = SettingsColors.current()
        let ink = if SystemInformation.HighContrast then p.text else p.muted
        let size = scale 16
        let x,y = (leading-size)/2,(scale 32-size)/2
        let box = Rectangle(x,y,size,size)
        if not (UiFace.glyph e.Graphics 0xE7F4 (RectangleF.op_Implicit box) ink) then
            use pen = new Pen(ink,float32 (scale 1))
            let middle = x+size/2
            e.Graphics.DrawRectangle(pen,x,y+scale 1,size-1,scale 10)
            e.Graphics.DrawLine(pen,middle,y+scale 11,middle,y+scale 14)
            e.Graphics.DrawLine(pen,middle-scale 4,y+scale 14,middle+scale 4,y+scale 14)

    member _.Titles = items |> List.map(fun (id,b) -> id,b.Text)
    member _.RawTitles = items |> List.map(fun (id,b) -> id,b.Original)
    member _.AddRequested = add.Click
    member _.ContextRequested = context.Publish
    member _.SetTabs tabs = setTabs tabs
    member _.Rename = rename.Publish
    member _.Renamed(id,actual) =
        pending <- false
        actual |> Option.iter(fun name ->
            let _,b = items |> List.find(fun (key,_) -> key=id)
            b.Original <- name
            labels())
    member _.Editing = editing.IsSome
    member _.EditVisibilityChanged = nameBox.VisibleChanged
    /// A context click edits the targeted name without selecting or switching desktops.
    member _.Edit id = items |> List.tryFind(fun (key,_) -> key=id) |> Option.iter(fun (_,b) -> edit id b)
    member _.EditFocused() = items |> List.tryFind(fun (_,b) -> b.Focused) |> Option.iter(fun (id,b) -> edit id b)
    member _.EditKey keys =
        if keys=Keys.Escape || keys=Keys.Enter || keys=(Keys.Control ||| Keys.S) then
            finishName (keys<>Keys.Escape) true
            true
        else false
    member _.CancelEdit() = finishName false false
    member _.InvalidateIcons() = contents <- Map.empty

    member private _.Arrange(reveal) =
        if not items.IsEmpty then
            let gap,side = scale 6,scale 32
            // Leave room for two drop targets even on a 420 px strip with both arrows.
            let minimum = scale 128+gap
            let available = this.Width-leading-(if canManage then side+gap else 0)
            let overflow = items.Length*minimum>available+gap
            let room = if overflow then available-2*(side+gap) else available
            capacity <- if overflow then max 1 ((room+gap)/minimum) else items.Length
            let width = max 1 (min (scale 192) ((room+gap)/capacity-gap))
            if reveal then
                let index = items |> List.findIndex(fun (id,_) -> id=active)
                first <- min index (max first (index-capacity+1))
            first <- max 0 (min first (items.Length-capacity))
            left.Bounds <- Rectangle(leading,0,side,side)
            right.Bounds <- Rectangle(leading+available-side,0,side,side)
            let addX = if overflow then available+gap else items.Length*(width+gap)
            add.Bounds <- Rectangle(leading+addX,0,side,side)
            // Keep both slots reserved during overflow so the tabs stay under the pointer.
            left.Visible <- overflow && first>0
            right.Visible <- overflow && first+capacity<items.Length
            for i,(_,b) in List.indexed items do
                let x = leading+(if overflow then side+gap else 0)+(i-first)*(width+gap)
                let visible = i>=first && i<first+capacity
                b.Bounds <- if visible then Rectangle(x,0,width,scale 32) else Rectangle.Empty
                b.Visible <- visible
            positionName()

    member _.Reveal id =
        items |> List.tryFindIndex(fun (key,_) -> key=id) |> Option.iter(fun i ->
            first <- min i (max first (i-capacity+1))
            this.Arrange(false))

    /// Pan the strip without selecting a page. A partial touchpad turn can
    /// arrive over several child controls before completing one notch.
    member _.ScrollWheel delta =
        if editing.IsSome || capacity<=0 || capacity>=items.Length then false else
        let now = Environment.TickCount
        let steps,rest = TabNavigation.wheelNotches wheelRest delta (now-lastWheel>400)
        lastWheel <- now
        wheelRest <- rest
        scrollBy -steps

    member _.Display(bounds:Rectangle,id,systemDesktop,pages,collect) =
        let reveal = this.Bounds<>bounds || active<>id || capacity=0
        if active<>id then finishName false false
        this.Bounds <- bounds
        active <- id
        visible <- systemDesktop
        contents <- pages |> Map.map(fun key (page:DesktopDraft) ->
            match contents.TryFind key with
            | Some((old,_,_) as cached) when obj.ReferenceEquals(old,page) -> cached
            | _ when page.groups.IsEmpty && page.loose.IsEmpty -> page,None,([],false)
            | _ ->
                let groups,loose = page.groups.Length,page.loose.Length
                let badge = {grouped=groups>0;number=string (if groups>0 then groups else loose)
                             description=tr (Strings.GroupEditor.desktopCount groups loose)}
                page,Some badge,collect page)
        if reveal then this.Arrange(true)
        update()

    member _.Choose = chosen.Publish
    member _.Pressed = pressed.Publish
    member _.Released = released.Publish
    member _.Step(direction:int,preview:Guid -> unit) =
        if not items.IsEmpty then
            let i = items |> List.findIndex(fun (id,_) -> id=active)
            let id,b = items.[(i+direction+items.Length)%items.Length]
            preview id
            if active=id && this.ContainsFocus then b.Focus() |> ignore

    member _.Target = target
    member _.Highlight aim =
        if target<>aim then
            target <- aim
            update()

    member _.Tabs =
        items |> List.choose(fun (id,b) ->
            if b.Width<=0 then None
            else Some(id,Rectangle(this.Left+b.Left,this.Top+b.Top,b.Width,b.Height)))

    member _.Hit(pt:Point) =
        if not (this.Bounds.Contains pt) then None
        else this.Tabs |> List.tryPick(fun (id,r) -> if r.Contains pt then Some id else None)
