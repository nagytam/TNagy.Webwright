# Waiting, errors and assertions

How actions wait, how failures inside callbacks surface, and how to assert on what the page reported.

## When something fails inside a callback

A route handler that throws aborts its request, so the page only sees a network error. Subscribe to the context's
`RouteHandlerFailed` to get the exception; `ContextTest` of the MSTest helpers writes it to the test output.

```csharp
context.RouteHandlerFailed += failure => Console.WriteLine($"{failure.Request.Url}: {failure.Exception}");
```

## Asserting on page errors

`Expect(page)` also checks what the page reported: console messages, uncaught errors and failed or HTTP-error
requests. The checks read the page's histories, which keep the last 200 entries and survive navigations, so clear
them before the action under test.

```csharp
await page.ClearConsoleMessagesAsync();
await page.ClearPageErrorsAsync();
await page.GotoAsync(url);

await Assertions.Expect(page).ToHaveNoConsoleErrorsAsync(ignore: new Regex("favicon"));
await Assertions.Expect(page).ToHaveNoPageErrorsAsync();
await Assertions.Expect(page).ToHaveNoFailedRequestsAsync();
await Assertions.Expect(page).ToHaveNoHttpErrorsAsync(ignore: new Regex("/analytics"));
await Assertions.Expect(page).ToHaveConsoleMessageAsync("saved", type: "log");
await Assertions.Expect(page).Not.ToHavePageErrorAsync(new Regex("TypeError"));
```

- `ToHaveNoConsoleErrorsAsync` looks at messages of type `error`. `ToHaveConsoleMessageAsync` takes exact text, or a
  `Regex`, and an optional `type` such as `"warning"`.
- `ToHaveNoPageErrorsAsync` and `ToHavePageErrorAsync` read the errors that the `PageError` event passes.
- `ToHaveNoFailedRequestsAsync` looks for requests that failed at the network level. `ToHaveNoHttpErrorsAsync` looks
  for responses with status 400 and above.
- The `ignore` pattern excludes messages, errors or URLs that match it. A failed assertion names what it found.

## Waiting and timeouts

- Actions wait for their element to be ready, and assertions retry, until a timeout: 30 s for actions and
  navigations (`SetDefaultTimeout`), 5 s for assertions (`Assertions.DefaultTimeout`). Retries start a few
  milliseconds apart and back off to 100 ms.
- The timeout also applies when the page cannot answer, for example while a dialog is open. Typing with a
  `Delay` is not cut off by it.
- Every action, wait and assertion takes a `CancellationToken`.
- A page's console, error, frame and crash events are delivered one at a time, in order. A handler that blocks
  holds back the ones after it.

