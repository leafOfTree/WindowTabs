namespace Bemo

open System
open System.Runtime.InteropServices
open System.Windows.Forms

type KeyboardHookCallback = IntPtr * KBDLLHOOKSTRUCT -> int option

module KeyboardTiming =
    // SendInput callers can supply their own timestamps.
    let delayed time (data:KBDLLHOOKSTRUCT) =
        data.flags &&& LlKeyboardHookFlags.LLKHF_INJECTED=0 && data.time<>0 && time-data.time>=1000

[<ReferenceEquality>]
type private KeyboardRegistration = {
    callback: KeyboardHookCallback
    reset: unit -> unit
    mutable active: bool
    mutable handle: IDisposable option
    mutable version: obj
    mutable timedOut: bool }

/// Windows can silently remove just one hook from the chain. Preserve the order of
/// the surviving hooks, including any shortcut recorder ahead of the switcher.
type KeyboardHookChain(install:KeyboardHookCallback -> IDisposable option, schedule:int -> unit, now:unit -> int) =
    let slots = Collections.Generic.List<KeyboardRegistration>()
    let mutable inside = 0
    let mutable deferred = false
    let mutable retries = 0
    let mutable disposed = false
    let attach slot version =
        install (fun input ->
            if disposed || not slot.active || not (obj.ReferenceEquals(slot.version,version)) then None
            else
                let message,data = input
                let started = now()
                slot.timedOut <- false
                inside <- inside+1
                try
                    // A timed-out press may already have reached Windows. Do not
                    // enqueue an action that would run before the recovery timer.
                    // Releases still have to clear any outstanding captures.
                    let down = int message=WindowMessages.WM_KEYDOWN || int message=WindowMessages.WM_SYSKEYDOWN
                    if down && KeyboardTiming.delayed started data then None
                    else slot.callback input
                finally
                    inside <- inside-1
                    let finished = now()
                    if slot.active && (KeyboardTiming.delayed finished data || finished-started>=1000) then
                        slot.timedOut <- true
                        deferred <- true
                    if inside=0 && deferred && not disposed then
                        deferred <- false
                        schedule 50)
    let release (handle:IDisposable option) = handle |> Option.iter(fun item -> item.Dispose())
    member _.Count = slots.Count
    member _.Register(callback,reset) =
        if disposed then raise (ObjectDisposedException("KeyboardHookChain"))
        let slot = { callback=callback; reset=reset; active=true; handle=None; version=obj(); timedOut=false }
        slots.Add slot
        slot.handle <- attach slot slot.version
        if slot.handle.IsNone then schedule 50
        { new IDisposable with
            member _.Dispose() =
                if slot.active then
                    slot.active <- false
                    slots.Remove slot |> ignore
                    release slot.handle
                    slot.handle <- None }

    member _.Check() =
        if disposed || slots.Count=0 then None
        elif inside>0 then deferred <- true; None
        else
            let first = slots.FindIndex(fun slot -> slot.timedOut || slot.handle.IsNone)
            if first<0 then
                retries <- 0
                None
            else
                // Windows inserts at the front. Reattach newer hooks to preserve priority,
                // but notify only the owners whose callbacks actually timed out.
                let current = slots.GetRange(first,slots.Count-first).ToArray()
                let expired = current |> Array.filter(fun slot -> slot.timedOut)
                let next = obj()
                let replacements = current |> Array.map(fun slot -> attach slot next)
                if DebugLog.enabled then
                    let missing = current |> Array.filter(fun slot -> slot.handle.IsNone) |> Array.length
                    let count = expired.Length
                    ThreadHelper.queueBackground(fun () ->
                        DebugLog.writef "Keyboard hook repair: timed out=%d uninstalled=%d" count missing)
                if Array.exists Option.isNone replacements then
                    // Keep any live hooks if even one replacement could not be installed.
                    replacements |> Array.iter release
                    if retries<2 then
                        retries <- retries+1
                        schedule (500*retries)
                    else retries <- 0
                    Some false
                else
                    retries <- 0
                    for i in 0..current.Length-1 do
                        let slot = current.[i]
                        let previous = slot.handle
                        slot.handle <- replacements.[i]
                        slot.version <- next
                        slot.timedOut <- false
                        release previous
                    // A reset can close the switcher and dispose its temporary hook.
                    for slot in expired do
                        if slot.active then slot.reset()
                    Some true

    interface IDisposable with
        member _.Dispose() =
            disposed <- true
            for slot in slots do
                slot.active <- false
                release slot.handle
                slot.handle <- None
            slots.Clear()

module KeyboardHooks =
    let mutable private recovered = 0L
    let mutable private failures = 0L
    let counts() = Threading.Interlocked.Read(&recovered),Threading.Interlocked.Read(&failures)

    let private install (callback:KeyboardHookCallback) =
        let proc nCode wParam lParam =
            let result =
                if nCode<0 then None
                else callback(wParam,Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam))
            match result with
            | Some rv -> rv
            | None -> WinUserApi.CallNextHookEx(IntPtr.Zero,nCode,wParam,lParam)
        let del = HOOKPROC(proc)
        let id = WinUserApi.SetWindowsHookEx(WindowHookTypes.WH_KEYBOARD_LL,del,WinBaseApi.GetModuleHandle(IntPtr.Zero),0)
        if id=IntPtr.Zero then None
        else
            Some { new IDisposable with
                    member _.Dispose() =
                        WinUserApi.UnhookWindowsHookEx(id) |> ignore
                        GC.KeepAlive(del) }

    type private Owner() =
        let timer = new Timer()
        let schedule delay =
            if not timer.Enabled then
                timer.Interval <- delay
                timer.Start()
        let now() = Environment.TickCount
        let chain = new KeyboardHookChain(install,schedule,now)
        do
            timer.Tick.Add(fun _ ->
                timer.Stop()
                match chain.Check() with
                | Some true -> Threading.Interlocked.Increment(&recovered) |> ignore
                | Some false -> Threading.Interlocked.Increment(&failures) |> ignore
                | None -> ())
        member _.Chain = chain
        interface IDisposable with
            member _.Dispose() =
                timer.Dispose()
                (chain :> IDisposable).Dispose()

    /// One message loop for the chain, including transient popup and recorder hooks.
    /// Only lifecycle changes wait for this thread. It never waits for a UI dispatcher.
    type private Pump() =
        let mutable mailbox : Control = null
        let mutable owner : Owner option = None
        let thread =
            use ready = new Threading.ManualResetEventSlim()
            let mutable failure = None
            let run() =
                try
                    use control = new Control()
                    control.CreateControl()
                    use hooks = new Owner()
                    mailbox <- control
                    owner <- Some hooks
                    ready.Set()
                    Application.Run()
                with error ->
                    if isNull mailbox then
                        failure <- Some(Runtime.ExceptionServices.ExceptionDispatchInfo.Capture error)
                        ready.Set()
                    else reraise()
            let worker = Threading.Thread(Threading.ThreadStart run,IsBackground=true,Name="WindowTabs keyboard")
            worker.SetApartmentState(Threading.ApartmentState.STA)
            worker.Start()
            ready.Wait()
            failure |> Option.iter(fun error -> error.Throw())
            worker
        member _.Send(action:unit -> 'a) =
            if Threading.Thread.CurrentThread=thread then action()
            else mailbox.Invoke(InvokeDelegate<'a>(action),null) :?> 'a
        member this.Register(callback,reset) =
            this.Send(fun () -> owner.Value.Chain.Register(callback,reset))
        member this.Stop() =
            this.Send(Application.ExitThread)
            if Threading.Thread.CurrentThread<>thread then thread.Join()

    // Retain the pump until an in-flight operation completes. Never wait for it under the lock.
    let private gate = obj()
    let mutable private pump : Pump option = None
    let mutable private clients = 0
    let private acquire start =
        lock gate (fun () ->
            if start && pump.IsNone then pump <- Some(Pump())
            if pump.IsSome then clients <- clients+1
            pump)
    let private release (worker:Pump) =
        let last =
            lock gate (fun () ->
                clients <- clients-1
                if clients=0 then pump <- None
                clients=0)
        if last then worker.Stop()

    /// Serialize changes to hook-owned state with physical input, including desktop switches.
    let synchronize action =
        match acquire false with
        | Some worker ->
            try worker.Send action
            finally release worker
        | None -> action()

    let register callback reset =
        let worker = (acquire true).Value
        let subscription =
            try worker.Register(callback,reset)
            with _ -> release worker; reraise()
        let mutable disposed = 0
        { new IDisposable with
            member _.Dispose() =
                if Threading.Interlocked.Exchange(&disposed,1)=0 then
                    try worker.Send subscription.Dispose
                    finally release worker }
