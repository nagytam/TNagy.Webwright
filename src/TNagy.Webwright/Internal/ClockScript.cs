namespace TNagy.Webwright.Internal;

/// <summary>
/// The fake clock of one document, <c>window.__webwright_clock</c>. The time it shows is derived from a state that
/// the library holds, so that all frames agree and documents loaded later continue from it.
/// </summary>
internal static class ClockScript
{
    public const string Source = """
(function (state) {
  if (window.__webwright_clock) { window.__webwright_clock.sync(state); return; }

  const RealDate = Date;
  const realSetTimeout = window.setTimeout.bind(window);
  const realClearTimeout = window.clearTimeout.bind(window);
  const origin = performance.now();

  // Ticks only go forward, and timers are due in ticks; the wall time is ticks plus an offset that can jump.
  let tickBase = 0, anchor = RealDate.now(), running = false, offset = 0, fixed = null;
  let faked = false, wake = null, sequence = 0;
  const timers = new Map();

  const ticks = () => tickBase + (running ? Math.max(0, RealDate.now() - anchor) : 0);
  const wall = () => fixed !== null ? fixed : Math.floor(offset + ticks());
  const freeze = () => { tickBase = ticks(); running = false; };

  function FakeDate(...args) {
    if (!new.target) return new RealDate(wall()).toString();
    return Reflect.construct(RealDate, args.length ? args : [wall()], new.target);
  }
  FakeDate.prototype = RealDate.prototype;
  FakeDate.now = () => wall();
  FakeDate.parse = RealDate.parse;
  FakeDate.UTC = RealDate.UTC;
  Object.defineProperty(FakeDate, 'name', { value: 'Date' });
  window.Date = FakeDate;

  const earliest = () => {
    let first = null;
    for (const timer of timers.values())
      if (!first || timer.due < first.due || (timer.due === first.due && timer.id < first.id)) first = timer;
    return first;
  };

  const fire = (timer) => {
    if (timer.period !== null) timer.due = Math.max(timer.due, ticks()) + timer.period;
    else timers.delete(timer.id);
    try {
      timer.run();
    } catch (error) {
      realSetTimeout(() => { throw error; });
    }
  };

  // While the clock runs, a real timer stands by for the next fake one.
  const schedule = () => {
    if (wake !== null) realClearTimeout(wake);
    wake = null;
    const next = running && earliest();
    if (next) wake = realSetTimeout(() => {
      wake = null;
      const now = ticks();
      for (let timer = earliest(), count = 0; timer && timer.due <= now && count < 1000; timer = earliest(), count++) fire(timer);
      schedule();
    }, Math.min(2147483647, Math.max(0, next.due - ticks())));
  };

  const add = (run, delay, period) => {
    const id = ++sequence;
    timers.set(id, { id, run, due: ticks() + delay, period });
    schedule();
    return id;
  };
  const remove = (id) => { if (timers.delete(Number(id))) schedule(); };
  const delayOf = (ms) => Math.max(0, Number(ms) || 0);
  const callable = (handler, args) => typeof handler === 'function'
    ? () => handler.apply(window, args)
    : () => (0, eval)(String(handler));

  const fakeTimers = () => {
    if (faked) return;
    faked = true;
    window.setTimeout = (handler, ms, ...args) => add(callable(handler, args), delayOf(ms), null);
    window.setInterval = (handler, ms, ...args) => add(callable(handler, args), Math.max(1, delayOf(ms)), Math.max(1, delayOf(ms)));
    window.clearTimeout = window.clearInterval = window.cancelAnimationFrame = window.cancelIdleCallback = remove;
    window.requestAnimationFrame = (callback) => add(() => callback(origin + ticks()), 16 - (Math.floor(ticks()) % 16), null);
    window.requestIdleCallback = (callback, options) =>
      add(() => callback({ didTimeout: false, timeRemaining: () => 50 }), delayOf(options && options.timeout), null);
    Object.defineProperty(performance, 'now', { configurable: true, value: () => origin + ticks() });
  };

  Object.defineProperty(window, '__webwright_clock', { value: {
    sync(next) {
      freeze();
      anchor = RealDate.now();
      running = next.running;
      offset = next.base + (running ? anchor - next.anchor : 0) - tickBase;
      fixed = next.fixed;
      if (next.timers) fakeTimers();
      schedule();
    },

    // Fires every timer that falls due, in order, repeats included.
    async runFor(ms) {
      freeze();
      const target = tickBase + ms;
      for (let timer = earliest(), count = 0; timer && timer.due <= target; timer = earliest()) {
        if (++count > 100000) throw new Error('The clock ran 100000 timers; is one rescheduling itself without delay?');
        tickBase = Math.max(tickBase, timer.due);
        fire(timer);
        for (let i = 0; i < 10; i++) await null;
      }
      tickBase = target;
    },

    // Jumps ahead; each timer that fell due fires once.
    async fastForward(ms) {
      freeze();
      tickBase += ms;
      const due = [...timers.values()].filter((t) => t.due <= tickBase).sort((a, b) => a.due - b.due || a.id - b.id);
      for (const timer of due) {
        if (!timers.has(timer.id)) continue;
        fire(timer);
        for (let i = 0; i < 10; i++) await null;
      }
    },
  } });

  window.__webwright_clock.sync(state);
})
""";
}
