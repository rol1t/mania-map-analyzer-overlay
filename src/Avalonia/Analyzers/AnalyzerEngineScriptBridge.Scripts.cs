using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using ManiaMapAnalyzerOverlay.Core.Analysis;

namespace ManiaMapAnalyzerOverlay.Avalonia.Analyzers;

public sealed partial class AnalyzerEngineScriptBridge
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    private static readonly Regex _relativeModuleImport = new(
        """^[\t ]*(?:(?:import|export)[\t ]+[^;\r\n]*?\bfrom[\t ]+|\}[\t ]*from[\t ]+|import[\t ]+)(?<quote>["'])(?<path>\.{1,2}/[^"'\r\n]+\.m?js)\k<quote>""",
        RegexOptions.Multiline | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex _relativeWasmUrl = new(
        """\bnew\s+URL\(\s*(?<quote>["'])(?<path>\.{1,2}/[^"'\r\n]+\.wasm)\k<quote>\s*,\s*import\.meta\.url\s*\)""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private string BuildBootstrapScript(string sessionId)
    {
        var manifest = _package.Manifest!;
        var (runtimePath, workerPath, modules) = ReadBootstrapModules(manifest.Runtime, manifest.Worker);
        var configuration = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["baseUrl"] = _upstreamRoot,
            ["pipelinePath"] = manifest.DefaultPipelinePath ?? string.Empty,
            ["pipelineExport"] = manifest.PipelineExport ?? string.Empty,
            ["riceAlgorithmPath"] = manifest.DefaultRiceAlgorithmPath ?? string.Empty,
            ["riceAlgorithmExport"] = manifest.RiceAlgorithmExport ?? string.Empty,
            ["lnAlgorithmPath"] = manifest.DefaultLnAlgorithmPath ?? string.Empty,
            ["lnAlgorithmExport"] = manifest.LnAlgorithmExport ?? string.Empty,
            ["companellaPath"] = manifest.DefaultCompanellaPath ?? string.Empty,
            ["companellaExport"] = manifest.CompanellaExport ?? string.Empty,
            ["mixedEstimatorPath"] = manifest.DefaultMixedEstimatorPath ?? string.Empty,
            ["mixedCompanellaExport"] = manifest.MixedCompanellaExport ?? string.Empty
        };

        var key = JsonSerializer.Serialize(_registryKey, _jsonOptions);
        var runtime = JsonSerializer.Serialize(runtimePath, _jsonOptions);
        var worker = JsonSerializer.Serialize(workerPath, _jsonOptions);
        var config = JsonSerializer.Serialize(configuration, _jsonOptions);
        var moduleSources = JsonSerializer.Serialize(modules, _jsonOptions);
        var prefix = JsonSerializer.Serialize(NativeMessagePrefix, _jsonOptions);
        var protocol = JsonSerializer.Serialize(_protocol, _jsonOptions);
        var protocolVersion = _protocolVersion.ToString();
        var serializedSessionId = JsonSerializer.Serialize(sessionId, _jsonOptions);
        var script = """
(async function() {
    const registry = globalThis.__maniaMapAnalyzerOverlayEngines || (globalThis.__maniaMapAnalyzerOverlayEngines = Object.create(null));
    const key = __KEY__;
    const sessionId = __SESSION_ID__;
    const configuration = __CONFIG__;
    const modules = __MODULES__;
    const documentUrl = /^https?:/i.test(globalThis.location.href)
        ? globalThis.location.href
        : "http://127.0.0.1:24050/";
    try { registry[key]?.dispose?.(); } catch (exception) { console.error("Disposing previous analyzer runtime failed", exception); }
    const state = { runtime: null, analyze: null, cancel: null, dispose: null };
    registry[key] = state;
    const prefix = __PREFIX__;
    const post = (message) => {
        const body = prefix + JSON.stringify({ ...message, engineId: key, sessionId });
        if (globalThis.chrome?.webview && typeof globalThis.chrome.webview.postMessage === "function") {
            globalThis.chrome.webview.postMessage(body);
            return;
        }
        if (globalThis.external && typeof globalThis.external.notify === "function") {
            globalThis.external.notify(body);
            return;
        }
        throw new Error("The native WebView message bridge is unavailable.");
    };
    const moduleUrls = new Map();
    const loading = new Set();
    const createModuleUrl = (path) => {
        if (moduleUrls.has(path)) return moduleUrls.get(path);
        if (loading.has(path)) throw new Error(`Circular analyzer module import: ${path}`);
        loading.add(path);
        const module = modules[path];
        let source = module.isWasm
            ? Uint8Array.from(atob(module.source), character => character.charCodeAt(0))
            : module.source;
        for (const dependency of module.imports) {
            source = source.slice(0, dependency.start) + createModuleUrl(dependency.path) + source.slice(dependency.end);
        }
        const url = URL.createObjectURL(new Blob([source], { type: module.isWasm ? "application/wasm" : "text/javascript" }));
        moduleUrls.set(path, url);
        loading.delete(path);
        return url;
    };
    state.dispose = () => {
        try {
            state.runtime?.dispose();
        } finally {
            for (const url of moduleUrls.values()) URL.revokeObjectURL(url);
            moduleUrls.clear();
        }
    };
    try {
        const workerUrl = createModuleUrl(__WORKER__);
        await new Promise((resolve, reject) => {
            const script = document.createElement("script");
            script.type = "module";
            script.src = createModuleUrl(__RUNTIME__);
            script.onload = () => { script.remove(); resolve(); };
            script.onerror = () => { script.remove(); reject(new Error("Failed to load analyzer runtime module.")); };
            (document.head || document.documentElement).appendChild(script);
        });
        const runtimeModule = globalThis.__maniaMapAnalyzerOverlayHeadlessRuntimeModule;
        if (!runtimeModule?.HeadlessAnalyzerRuntime) {
            throw new Error("The headless analyzer module loaded without exporting HeadlessAnalyzerRuntime.");
        }
        const runtime = new runtimeModule.HeadlessAnalyzerRuntime({
            workerUrl,
            configuration: { ...configuration, baseUrl: new URL(configuration.baseUrl, documentUrl).href },
            supersedePending: false,
        });
        state.runtime = runtime;
        state.analyze = (request) => runtime.analyze(request).then(
            (response) => post(response),
            (exception) => post({
                protocol: __PROTOCOL__,
                protocolVersion: __PROTOCOL_VERSION__,
                type: exception?.code === "ANALYSIS_CANCELLED" ? "analysis.cancelled" : "analysis.error",
                correlationId: request?.correlationId || "",
                status: exception?.code === "ANALYSIS_CANCELLED" ? "cancelled" : "error",
                error: { code: exception?.code || "ANALYSIS_FAILED", message: exception?.message || String(exception), details: exception?.details || null },
            }),
        );
        state.cancel = (correlationId, reason) => runtime.cancel(correlationId, reason);
        const ready = await runtime.initialize();
        post(ready);
    } catch (exception) {
        try {
            state.dispose();
        } catch (disposeException) {
            console.error("Disposing failed analyzer runtime failed", disposeException);
        }
        post({
            protocol: __PROTOCOL__,
            protocolVersion: __PROTOCOL_VERSION__,
            type: "runtime.ready",
            status: "error",
            error: { code: exception?.code || "RUNTIME_BOOTSTRAP_FAILED", message: exception?.message || String(exception), details: exception?.details || null },
        });
    }
})();
""";
        return script
            .Replace("__KEY__", key, StringComparison.Ordinal)
            .Replace("__SESSION_ID__", serializedSessionId, StringComparison.Ordinal)
            .Replace("__PREFIX__", prefix, StringComparison.Ordinal)
            .Replace("__RUNTIME__", runtime, StringComparison.Ordinal)
            .Replace("__WORKER__", worker, StringComparison.Ordinal)
            .Replace("__CONFIG__", config, StringComparison.Ordinal)
            .Replace("__PROTOCOL__", protocol, StringComparison.Ordinal)
            .Replace("__PROTOCOL_VERSION__", protocolVersion, StringComparison.Ordinal)
            .Replace("__MODULES__", moduleSources, StringComparison.Ordinal);
    }

    private string BuildAnalyzeScript(AnalysisRequest request, string correlationId)
    {
        var options = request.Options.ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        var payload = new
        {
            rawText = request.BeatmapContent,
            requestedAlgorithm = request.RequestedAlgorithm,
            options,
            includeRawResult = false,
            correlationId,
            rate = request.Rate,
            speedRate = request.Rate,
            mods = request.Mods
        };
        var json = JsonSerializer.Serialize(payload, _jsonOptions);
        var key = JsonSerializer.Serialize(_registryKey, _jsonOptions);
        var script = """
(function() {
    const state = globalThis.__maniaMapAnalyzerOverlayEngines?.[__KEY__];
    const request = __REQUEST__;
    if (!state?.analyze) {
        throw new Error("The analyzer runtime is not ready.");
    }
    void state.analyze(request);
})();
""";
        return script
            .Replace("__KEY__", key, StringComparison.Ordinal)
            .Replace("__REQUEST__", json, StringComparison.Ordinal);
    }

    private string BuildCancelScript(string correlationId, string reason)
    {
        var key = JsonSerializer.Serialize(_registryKey, _jsonOptions);
        var id = JsonSerializer.Serialize(correlationId, _jsonOptions);
        var serializedReason = JsonSerializer.Serialize(reason, _jsonOptions);
        var script = """
(function() {
    const state = globalThis.__maniaMapAnalyzerOverlayEngines?.[__KEY__];
    state?.cancel?.(__ID__, __REASON__);
})();
""";
        return script
            .Replace("__KEY__", key, StringComparison.Ordinal)
            .Replace("__ID__", id, StringComparison.Ordinal)
            .Replace("__REASON__", serializedReason, StringComparison.Ordinal);
    }

    private string BuildResetScript()
    {
        var key = JsonSerializer.Serialize(_registryKey, _jsonOptions);
        var script = """
(function() {
    const registry = globalThis.__maniaMapAnalyzerOverlayEngines;
    const state = registry?.[__KEY__];
    try { state?.dispose?.(); } finally {
        if (registry) delete registry[__KEY__];
    }
})();
""";
        return script.Replace("__KEY__", key, StringComparison.Ordinal);
    }

    private (string Runtime, string Worker, Dictionary<string, BootstrapModule> Modules) ReadBootstrapModules(string runtime, string worker)
    {
        var modules = new Dictionary<string, BootstrapModule>(StringComparer.Ordinal);
        var runtimePath = ReadModule(runtime);
        var workerPath = ReadModule(worker);
        return (runtimePath, workerPath, modules);

        string ReadModule(string relativePath)
        {
            var fullPath = _package.ResolveContainedFile(relativePath)!;
            var key = Path.GetRelativePath(_package.PackageDirectory, fullPath).Replace('\\', '/');
            if (modules.ContainsKey(key))
            {
                return key;
            }

            var imports = new List<BootstrapImport>();
            if (Path.GetExtension(key).Equals(".wasm", StringComparison.OrdinalIgnoreCase))
            {
                modules.Add(key, new BootstrapModule(Convert.ToBase64String(File.ReadAllBytes(fullPath)), imports, IsWasm: true));
                return key;
            }

            var source = File.ReadAllText(fullPath);
            modules.Add(key, new BootstrapModule(source, imports));

            // Blob module URLs have no directory for relative imports. Include the full
            // package graph and rewrite the original offsets from right to left.
            var dependencies = _relativeModuleImport.Matches(source).Concat(_relativeWasmUrl.Matches(source));
            foreach (var match in dependencies.OrderByDescending(match => match.Index))
            {
                var specifier = match.Groups["path"];
                var dependencyPath = Path.GetFullPath(specifier.Value, Path.GetDirectoryName(fullPath)!);
                var dependency = ReadModule(Path.GetRelativePath(_package.PackageDirectory, dependencyPath));
                imports.Add(new BootstrapImport(specifier.Index, specifier.Index + specifier.Length, dependency));
            }

            return key;
        }
    }

    private sealed record BootstrapModule(string Source, List<BootstrapImport> Imports, bool IsWasm = false);

    private sealed record BootstrapImport(int Start, int End, string Path);

    private static string NormalizeRoot(string path)
    {
        var normalized = path.Trim().Replace('\\', '/');
        if (!normalized.StartsWith('/'))
        {
            normalized = "/" + normalized;
        }

        return normalized.EndsWith('/') ? normalized : normalized + "/";
    }
}
