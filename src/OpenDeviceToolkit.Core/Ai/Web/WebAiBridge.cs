using System.Text.Json;

namespace OpenDeviceToolkit.Core.Ai.Web;

/// <summary>One photo-analysis request against a free web chat.</summary>
public sealed record WebAiRequest
{
    public required BrowserTarget Target { get; init; }
    public required string Prompt { get; init; }
    public IReadOnlyList<string> Images { get; init; } = Array.Empty<string>();
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(3);
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(4);
}

/// <summary>
/// The outcome of driving a web chat. <see cref="NeedsLogin"/> means the site
/// showed a sign-in wall, which is the one failure the operator can fix in a
/// few seconds; everything else is reported as a layout or transport failure.
/// </summary>
public sealed record WebAiResult(
    bool Ok,
    string Reply,
    string? Error,
    string? PageUrl,
    bool NeedsLogin,
    TimeSpan Elapsed);

/// <summary>
/// Drives a Chromium page through CDP: navigate, attach files, type a prompt,
/// submit, then read the answer until it stops changing.
///
/// This is browser automation of the operator's own signed-in account, not an
/// API. It is inherently best-effort: the sites change their DOM without
/// warning, so every failure is reported plainly and the caller can always fall
/// back to the paste-back packet, which needs no browser at all.
/// </summary>
public static class WebAiBridge
{
    private static readonly string[] AttachButtonSelectors =
    {
        "button[aria-label*=\"ttach\" i]",
        "button[aria-label*=\"upload\" i]",
        "button[aria-label*=\"add files\" i]",
        "button[aria-label*=\"add photos\" i]",
        "button[aria-label*=\"photo\" i]",
        "button[aria-label*=\"image\" i]",
        "button[aria-label*=\"file\" i]",
        "button[title*=\"ttach\" i]",
        "button[title*=\"upload\" i]"
    };

    private static readonly string[] UploadMenuTerms =
    {
        "upload", "photo", "image", "file", "camera"
    };

    // Names as a screen reader announces them. These are used only when no
    // curated selector matches, so a CSS redesign still has a way in.
    private static readonly string[] ComposerNameTerms =
    {
        "message", "prompt", "ask", "chat", "type", "anything"
    };

    private static readonly string[] SendButtonNames =
    {
        "send message", "send", "submit", "run"
    };

    private static readonly string[] AttachButtonNames =
    {
        "attach", "upload", "add photo", "add image", "add file", "photo", "image", "file"
    };

    public static async Task<WebAiResult> AskAsync(
        BrowserSession session,
        WebAiRequest request,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Prompt))
            throw new ArgumentException("A prompt is required.", nameof(request));

        foreach (var image in request.Images)
        {
            if (!File.Exists(image))
                return new WebAiResult(false, string.Empty, $"Photo not found: {image}", null, false, TimeSpan.Zero);
        }

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var tab = await session.GetPageAsync(cancellationToken).ConfigureAwait(false);
        log?.Invoke($"Opening {request.Target.DisplayName} in the ODT browser profile.");

        await using var cdp = await CdpClient.ConnectAsync(new Uri(tab.WebSocketUrl), TimeSpan.FromSeconds(20), cancellationToken)
            .ConfigureAwait(false);

        await SafeSendAsync(cdp, "Page.enable", cancellationToken).ConfigureAwait(false);
        await SafeSendAsync(cdp, "DOM.enable", cancellationToken).ConfigureAwait(false);

        await cdp.SendAsync("Page.navigate", new { url = request.Target.Url }, cancellationToken).ConfigureAwait(false);

        var loaded = await WaitUntilAsync(
            async () => string.Equals(await cdp.EvaluateStringAsync("document.readyState", cancellationToken).ConfigureAwait(false), "complete", StringComparison.OrdinalIgnoreCase),
            TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);

        if (!loaded)
            return Failure(stopwatch, "The page did not finish loading. Check the network connection and retry.", null, false);

        log?.Invoke("Waiting for the message box...");
        var composer = await WaitForComposerAsync(cdp, request.Target, TimeSpan.FromSeconds(60), cancellationToken)
            .ConfigureAwait(false);

        if (composer != ComposerState.Ready)
        {
            var body = await cdp.EvaluateStringAsync("(document.body&&document.body.innerText||'').slice(0,4000)", cancellationToken)
                .ConfigureAwait(false) ?? string.Empty;
            var url = await cdp.EvaluateStringAsync("location.href", cancellationToken).ConfigureAwait(false) ?? tab.Url;
            var needsLogin = composer == ComposerState.SignIn || LooksLikeSignIn(url, body, request.Target);
            var message = needsLogin
                ? $"The ODT browser profile is not signed in to {request.Target.DisplayName}. Run: odt webai login --site {request.Target.Id}"
                : $"Could not find the message box on {request.Target.DisplayName}. The site layout may have changed; use 'odt photo --manual' and paste the packet in by hand.";
            return Failure(stopwatch, message, url, needsLogin);
        }

        if (request.Images.Count > 0)
        {
            log?.Invoke($"Attaching {request.Images.Count} photo(s)...");
            var attached = await AttachImagesAsync(cdp, request.Images, log, cancellationToken).ConfigureAwait(false);
            if (!attached)
            {
                return Failure(stopwatch,
                    "Could not find the site's photo upload control. Nothing was sent, because an answer without the photos would be worthless. Use 'odt photo --manual' and attach them yourself.",
                    null, false);
            }

            log?.Invoke("Photos attached.");
        }

        log?.Invoke("Typing the request...");
        await FocusComposerAsync(cdp, cancellationToken).ConfigureAwait(false);
        await cdp.SendAsync("Input.insertText", new { text = request.Prompt }, cancellationToken).ConfigureAwait(false);
        await Task.Delay(250, cancellationToken).ConfigureAwait(false);

        var length = await cdp.EvaluateIntAsync(ComposerTextLengthJs, cancellationToken).ConfigureAwait(false) ?? 0;
        if (length < Math.Min(10, request.Prompt.Length))
            await SetComposerTextAsync(cdp, request.Prompt, cancellationToken).ConfigureAwait(false);

        log?.Invoke("Submitting...");
        await SubmitAsync(cdp, request.Target, cancellationToken).ConfigureAwait(false);

        var started = await WaitUntilAsync(
            async () => (await GetReplyTextAsync(cdp, request.Target, cancellationToken).ConfigureAwait(false)).Length > 0,
            TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);

        if (!started)
        {
            // One more explicit attempt: some editors ignore the first Enter.
            await PressEnterAsync(cdp, cancellationToken).ConfigureAwait(false);
            started = await WaitUntilAsync(
                async () => (await GetReplyTextAsync(cdp, request.Target, cancellationToken).ConfigureAwait(false)).Length > 0,
                TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
        }

        if (!started)
            return Failure(stopwatch, "The prompt was typed but the site never started a reply. Use 'odt photo --manual' if this keeps happening.", null, false);

        log?.Invoke("Waiting for the reply to finish...");
        var reply = await WaitForReplyAsync(cdp, request.Target, request, cancellationToken).ConfigureAwait(false);
        var pageUrl = await cdp.EvaluateStringAsync("location.href", cancellationToken).ConfigureAwait(false) ?? request.Target.Url;

        if (reply.Text.Length == 0)
            return Failure(stopwatch, "The site did not produce any readable text. The reply selector may no longer match.", pageUrl, false);

        var incomplete = reply.TimedOut
            ? "The reply was still changing when the timeout expired; it may be incomplete."
            : null;

        return new WebAiResult(true, reply.Text, incomplete, pageUrl, false, stopwatch.Elapsed);
    }

    private static WebAiResult Failure(System.Diagnostics.Stopwatch stopwatch, string message, string? pageUrl, bool needsLogin) =>
        new(false, string.Empty, message, pageUrl, needsLogin, stopwatch.Elapsed);

    private static async Task<(string Text, bool TimedOut)> WaitForReplyAsync(
        CdpClient cdp,
        BrowserTarget target,
        WebAiRequest request,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + request.Timeout;
        var best = string.Empty;
        var stableSince = DateTime.UtcNow;

        while (DateTime.UtcNow < deadline)
        {
            var text = await GetReplyTextAsync(cdp, target, cancellationToken).ConfigureAwait(false);
            var generating = await IsGeneratingAsync(cdp, cancellationToken).ConfigureAwait(false);

            if (text.Length > best.Length)
            {
                best = text;
                stableSince = DateTime.UtcNow;
            }

            // The clock only resets when the text actually grows, so an unchanged
            // reply can settle even while the poll loop keeps running.
            if (best.Length > 0 && !generating && DateTime.UtcNow - stableSince >= request.SettleTime)
                return (best, false);

            await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
        }

        return (best, true);
    }

    private static async Task<bool> SubmitAsync(CdpClient cdp, BrowserTarget target, CancellationToken cancellationToken)
    {
        var clicked = await ClickAnyAsync(cdp, target.SendSelectors, cancellationToken).ConfigureAwait(false);

        // Redesign fallback: ask the accessibility tree for the button a screen
        // reader would call "Send". It survives class and markup changes.
        if (clicked is null && await ClickAxButtonAsync(cdp, SendButtonNames, cancellationToken).ConfigureAwait(false))
            clicked = "accessibility";

        if (clicked is null)
            await PressEnterAsync(cdp, cancellationToken).ConfigureAwait(false);

        return clicked is not null;
    }

    private static async Task PressEnterAsync(CdpClient cdp, CancellationToken cancellationToken)
    {
        var key = new
        {
            type = "keyDown",
            key = "Enter",
            code = "Enter",
            windowsVirtualKeyCode = 13,
            nativeVirtualKeyCode = 13
        };

        await cdp.SendAsync("Input.dispatchKeyEvent", key, cancellationToken).ConfigureAwait(false);
        await cdp.SendAsync("Input.dispatchKeyEvent", new
        {
            type = "keyUp",
            key = "Enter",
            code = "Enter",
            windowsVirtualKeyCode = 13,
            nativeVirtualKeyCode = 13
        }, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> AttachImagesAsync(
        CdpClient cdp,
        IReadOnlyList<string> files,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (await TrySetFilesAsync(cdp, files, cancellationToken).ConfigureAwait(false))
                return true;

            if (attempt == 0)
            {
                log?.Invoke("No file input yet; looking for the attach button...");
                if (await ClickAnyAsync(cdp, AttachButtonSelectors, cancellationToken).ConfigureAwait(false) is null)
                    await ClickAxButtonAsync(cdp, AttachButtonNames, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                log?.Invoke("Looking for an upload menu item...");
                if (await ClickByTextAsync(cdp, UploadMenuTerms, cancellationToken).ConfigureAwait(false) is null)
                    await ClickAxButtonAsync(cdp, UploadMenuTerms, cancellationToken).ConfigureAwait(false);
            }

            await Task.Delay(1200, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    private static async Task<bool> TrySetFilesAsync(CdpClient cdp, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var probe = await cdp.EvaluateValueAsync(FileInputProbeJs, cancellationToken).ConfigureAwait(false);
        if (probe is not { ValueKind: JsonValueKind.Object })
            return false;

        var documentResult = await cdp.SendAsync("DOM.getDocument", new { depth = 0 }, cancellationToken).ConfigureAwait(false);
        if (!documentResult.TryGetProperty("root", out var root) || !root.TryGetProperty("nodeId", out var rootIdElement))
            return false;

        var query = await cdp.SendAsync("DOM.querySelector", new
        {
            nodeId = rootIdElement.GetInt32(),
            selector = "input[data-odt-file=\"1\"]"
        }, cancellationToken).ConfigureAwait(false);

        if (!query.TryGetProperty("nodeId", out var nodeIdElement) || nodeIdElement.GetInt32() == 0)
            return false;

        await cdp.SendAsync("DOM.setFileInputFiles", new
        {
            files,
            nodeId = nodeIdElement.GetInt32()
        }, cancellationToken).ConfigureAwait(false);

        await Task.Delay(1500, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static async Task<string?> MarkComposerAsync(CdpClient cdp, BrowserTarget target, CancellationToken cancellationToken)
    {
        var expression = MarkComposerJs + "(" + JsonSerializer.Serialize(target.ComposerSelectors.ToArray()) + ")";
        return await cdp.EvaluateStringAsync(expression, cancellationToken).ConfigureAwait(false);
    }

    private static async Task FocusComposerAsync(CdpClient cdp, CancellationToken cancellationToken)
    {
        await cdp.EvaluateValueAsync(FocusComposerJs, cancellationToken).ConfigureAwait(false);
    }

    private static async Task SetComposerTextAsync(CdpClient cdp, string text, CancellationToken cancellationToken)
    {
        var expression = SetComposerTextPrefix + JsonSerializer.Serialize(text) + ")";
        await cdp.EvaluateValueAsync(expression, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> ClickAnyAsync(CdpClient cdp, IReadOnlyList<string> selectors, CancellationToken cancellationToken)
    {
        var expression = ClickAnyJs + "(" + JsonSerializer.Serialize(selectors.ToArray()) + ")";
        return await cdp.EvaluateStringAsync(expression, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Clicks the first button whose accessible name contains one of the terms.
    /// This is the same information a screen reader uses, so it does not care
    /// what the site calls its CSS classes.
    /// </summary>
    private static async Task<bool> ClickAxButtonAsync(
        CdpClient cdp,
        IReadOnlyList<string> nameTerms,
        CancellationToken cancellationToken)
    {
        try
        {
            var tree = await cdp.SendAsync("Accessibility.getFullAXTree", null, cancellationToken).ConfigureAwait(false);
            var node = AxTree.Find(tree, "button", nameTerms);
            if (node is null)
                return false;

            return await CallOnNodeAsync(
                cdp,
                node.BackendNodeId,
                "function(){if(!this.getClientRects().length||this.disabled)return false;this.click();return true;}",
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Accessibility domain unavailable or the node went away.
            return false;
        }
    }

    private static async Task<bool> MarkComposerByAxAsync(CdpClient cdp, CancellationToken cancellationToken)
    {
        try
        {
            var tree = await cdp.SendAsync("Accessibility.getFullAXTree", null, cancellationToken).ConfigureAwait(false);
            var node = AxTree.Find(tree, "textbox", ComposerNameTerms) ?? AxTree.Find(tree, "textbox", null);
            if (node is null)
                return false;

            return await CallOnNodeAsync(
                cdp,
                node.BackendNodeId,
                "function(){if(!this.getClientRects().length)return false;this.setAttribute('data-odt-composer','1');this.focus();return true;}",
                cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<bool> CallOnNodeAsync(
        CdpClient cdp,
        int backendNodeId,
        string functionDeclaration,
        CancellationToken cancellationToken)
    {
        try
        {
            var resolved = await cdp.SendAsync("DOM.resolveNode", new { backendNodeId }, cancellationToken).ConfigureAwait(false);
            if (!resolved.TryGetProperty("object", out var obj)
                || !obj.TryGetProperty("objectId", out var objectIdElement)
                || objectIdElement.GetString() is not { Length: > 0 } objectId)
                return false;

            var call = await cdp.SendAsync("Runtime.callFunctionOn", new
            {
                objectId,
                functionDeclaration,
                returnByValue = true
            }, cancellationToken).ConfigureAwait(false);

            return call.TryGetProperty("result", out var result)
                   && result.TryGetProperty("value", out var value)
                   && value.ValueKind == JsonValueKind.True;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<string?> ClickByTextAsync(CdpClient cdp, IReadOnlyList<string> terms, CancellationToken cancellationToken)
    {
        var expression = ClickByTextJs + "(" + JsonSerializer.Serialize(terms.ToArray()) + ")";
        return await cdp.EvaluateStringAsync(expression, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> GetReplyTextAsync(CdpClient cdp, BrowserTarget target, CancellationToken cancellationToken)
    {
        var expression = ReplyTextJs + "(" + JsonSerializer.Serialize(target.ReplySelectors.ToArray()) + ")";
        return await cdp.EvaluateStringAsync(expression, cancellationToken).ConfigureAwait(false) ?? string.Empty;
    }

    private static async Task<bool> IsGeneratingAsync(CdpClient cdp, CancellationToken cancellationToken) =>
        await cdp.EvaluateValueAsync(GeneratingJs, cancellationToken).ConfigureAwait(false) is { ValueKind: JsonValueKind.True };

    private static async Task SafeSendAsync(CdpClient cdp, string method, CancellationToken cancellationToken)
    {
        try
        {
            await cdp.SendAsync(method, null, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Enabling a domain is an optimisation, not a requirement.
        }
    }

    private static bool LooksLikeSignIn(string url, string body, BrowserTarget target)
    {
        if (url.Contains("accounts.google.com", StringComparison.OrdinalIgnoreCase)
            || url.Contains("login", StringComparison.OrdinalIgnoreCase)
            || url.Contains("signin", StringComparison.OrdinalIgnoreCase)
            || url.Contains("auth", StringComparison.OrdinalIgnoreCase))
            return true;

        var lower = body.ToLowerInvariant();
        return target.LoginMarkers.Any(marker => lower.Contains(marker, StringComparison.Ordinal));
    }

    private enum ComposerState
    {
        Ready,
        SignIn,
        Missing
    }

    /// <summary>
    /// Waits for the message box, but gives up early when the page is clearly a
    /// sign-in wall instead of making the operator wait a full minute for a
    /// failure they can fix in ten seconds.
    /// </summary>
    private static async Task<ComposerState> WaitForComposerAsync(
        CdpClient cdp,
        BrowserTarget target,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        var checks = 0;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await MarkComposerAsync(cdp, target, cancellationToken).ConfigureAwait(false) is not null)
                return ComposerState.Ready;

            checks++;

            // Selectors first (fast and precise). If the site was restyled, fall
            // back to the accessibility tree before assuming the page is wrong.
            if (checks % 2 == 0 && await MarkComposerByAxAsync(cdp, cancellationToken).ConfigureAwait(false))
                return ComposerState.Ready;

            if (checks % 4 == 0)
            {
                var url = await cdp.EvaluateStringAsync("location.href", cancellationToken).ConfigureAwait(false) ?? string.Empty;
                var body = await cdp.EvaluateStringAsync("(document.body&&document.body.innerText||'').slice(0,1500)", cancellationToken)
                    .ConfigureAwait(false) ?? string.Empty;

                if (LooksLikeSignIn(url, body, target))
                    return ComposerState.SignIn;
            }

            await Task.Delay(700, cancellationToken).ConfigureAwait(false);
        }

        return ComposerState.Missing;
    }

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await condition().ConfigureAwait(false))
                return true;

            await Task.Delay(700, cancellationToken).ConfigureAwait(false);
        }

        return await condition().ConfigureAwait(false);
    }

    private const string MarkComposerJs =
        """(function(s){for(const sel of s){for(const el of document.querySelectorAll(sel)){if(el.getClientRects().length){el.setAttribute('data-odt-composer','1');return sel;}}}return null;})""";

    private const string FocusComposerJs =
        """(function(){const el=document.querySelector('[data-odt-composer="1"]');if(!el)return false;el.focus();try{const r=document.createRange();r.selectNodeContents(el);r.collapse(false);const s=window.getSelection();s.removeAllRanges();s.addRange(r);}catch(e){}return true;})()""";

    private const string ComposerTextLengthJs =
        """(function(){const el=document.querySelector('[data-odt-composer="1"]');if(!el)return 0;const v=(el.value!==undefined?el.value:(el.innerText||el.textContent||''));return v.length;})()""";

    private const string SetComposerTextPrefix =
        "(function(t){const el=document.querySelector('[data-odt-composer=\"1\"]');if(!el)return false;if(el.value!==undefined){el.value=t;el.dispatchEvent(new Event('input',{bubbles:true}));}else{el.textContent=t;el.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:t}));}return true;})(";

    private const string ClickAnyJs =
        """(function(s){for(const sel of s){for(const el of document.querySelectorAll(sel)){if(el.getClientRects().length&&!el.disabled){el.click();return sel;}}}return null;})""";

    private const string ClickByTextJs =
        """(function(t){const els=[...document.querySelectorAll('button,[role="menuitem"],[role="option"],[role="button"]')];for(const el of els){const txt=((el.innerText||el.getAttribute('aria-label')||'')+'').toLowerCase();if(!txt||!el.getClientRects().length)continue;for(const term of t){if(txt.includes(term)){el.click();return txt;}}}return null;})""";

    private const string FileInputProbeJs =
        """(function(){const inputs=[...document.querySelectorAll('input[type=file]')];if(!inputs.length)return null;const el=inputs.find(i=>i.getClientRects().length)||inputs[0];el.setAttribute('data-odt-file','1');return {accept:el.accept||'',multiple:!!el.multiple};})()""";

    // Reading the answer is the hardest part to make redesign-proof. Curated
    // selectors win when they work. Otherwise: the last article/assistant turn,
    // then the last leaf-like block of real text that is not the composer. That
    // covers renamed classes, which is the most common redesign.
    private const string ReplyTextJs =
        """(function(s){let best='';for(const sel of s){const els=document.querySelectorAll(sel);if(!els.length)continue;const el=els[els.length-1];const t=(el.innerText||el.textContent||'').trim();if(t.length>best.length)best=t;}if(best.length>60)return best;const comp=document.querySelector('[data-odt-composer="1"]');const turns=[...document.querySelectorAll('article,[role="article"],[data-message-author-role="assistant"]')];for(let i=turns.length-1;i>=0;i--){const t=(turns[i].innerText||'').trim();if(t.length>best.length)best=t;}if(best.length>60)return best;let leaf='';for(const el of document.querySelectorAll('main div,main section,main article')){if(!el.getClientRects().length)continue;if(comp&&(el.contains(comp)||comp.contains(el)))continue;if(el.querySelector('nav,header,footer,[data-odt-composer="1"]'))continue;const t=(el.innerText||'').trim();if(t.length<80)continue;let childMost=false;for(const c of el.children){const ct=(c.innerText||'').trim();if(ct.length>t.length*0.8){childMost=true;break;}}if(childMost)continue;leaf=t;}return leaf.length>best.length?leaf:best;})""";

    private const string GeneratingJs =
        """(function(){const sels=['button[aria-label*="Stop" i]','[aria-label*="stop generating" i]','[data-testid*="stop" i]','.result-streaming','.loading-indicator','.animate-pulse'];for(const s of sels){for(const el of document.querySelectorAll(s)){if(el.getClientRects().length)return true;}}return false;})""";
}
