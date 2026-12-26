using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.Networking;

namespace EchoSound.Companion
{
    /// <summary>Owns the bundled CPU servers. Nothing is installed or downloaded on a player's PC.</summary>
    public sealed class LocalAiRuntime : MonoBehaviour
    {
        public const string LanguageModel = "Qwen_Qwen3.5-4B-Q4_K_M.gguf";
        public const string SpeechModel = "ggml-base-q5_1.bin";
        public const string VadModel = "ggml-silero-v5.1.2.bin";
        private static LocalAiRuntime instance;
        public static LocalAiRuntime Instance
        {
            get
            {
                if (instance == null)
                {
                    var host = new GameObject("Local AI runtime");
                    instance = host.AddComponent<LocalAiRuntime>();
                    DontDestroyOnLoad(host);
                }
                return instance;
            }
        }

        public bool ChatReady { get; private set; }
        public bool SpeechReady { get; private set; }
        public bool ChatStarting { get; private set; }
        public bool SpeechStarting { get; private set; }
        public string ChatError { get; private set; }
        public string SpeechError { get; private set; }
        public string ChatUrl { get; private set; }
        public string SpeechUrl { get; private set; }
        public string ApiKey { get; private set; }
        private OwnedServer chat;
        private OwnedServer speech;
        private Coroutine chatStartup;

        public static string BundleRoot => Application.isEditor
            ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Runtime/AI"))
            : Path.Combine(Application.streamingAssetsPath, "AI");

        private void Awake()
        {
            instance = this;
            ApiKey = Guid.NewGuid().ToString("N");
            SpeechStarting = true;
            StartCoroutine(StartServer(false));
        }

        // Speech starts with the runtime; the language model starts when a companion first asks for it.
        public void EnsureChatStarted()
        {
            if (ChatReady || ChatStarting || ChatError != null) return;
            ChatStarting = true;
            chatStartup = StartCoroutine(StartServer(true, gpu: true));
        }

        public void StopChat()
        {
            if (chatStartup != null) StopCoroutine(chatStartup);
            chatStartup = null;
            chat?.Dispose();
            chat = null;
            ChatStarting = ChatReady = false;
            ChatError = null;
        }

        /// <param name="gpu">
        /// Puts every model layer on the GPU (Metal on macOS, Vulkan on Windows); an engine without a usable GPU
        /// ignores it. When the GPU start fails, for example for lack of video memory, the model starts again on the CPU.
        /// </param>
        private IEnumerator StartServer(bool language, bool gpu = false)
        {
            string error = null;
            OwnedServer server = null;
            string endpoint = null;
            try
            {
                string executable = ServerExecutable(language);
                string model = Path.Combine(BundleRoot, "models", language ? LanguageModel : SpeechModel);
                string vad = Path.Combine(BundleRoot, "models", VadModel);
                foreach (string file in language ? new[] { executable, model } : new[] { executable, model, vad })
                    if (!File.Exists(file))
                        throw new FileNotFoundException("AI bundle is incomplete. Missing " + file + (OnWindows ? "" : ". Run Tools/Prepare-LocalAI.sh."), file);
                int port = FreePort();
                int threads = Mathf.Clamp(SystemInfo.processorCount / 2, 1, 4);
                endpoint = "http://127.0.0.1:" + port;
                string args = language
                    ? $"-m {Quote(model)} --host 127.0.0.1 --port {port} -ngl {(gpu ? 99 : 0)} -c 4096 -np 1 -t {threads} -tb {threads} --jinja --reasoning-budget 0 --api-key {ApiKey}"
                    : $"-m {Quote(model)} --host 127.0.0.1 --port {port} -ng -t {threads} --vad -vm {Quote(vad)} -vp 300 -nlp";
                server = new OwnedServer(executable, args);
                if (language) { chat = server; ChatUrl = endpoint + "/v1/chat/completions"; }
                else { speech = server; SpeechUrl = endpoint + "/inference"; }
            }
            catch (Exception exception) { error = exception.Message; }

            float deadline = Time.realtimeSinceStartup + 120;
            while (error == null && Time.realtimeSinceStartup < deadline)
            {
                if (server.HasExited) { error = server.Diagnostic; break; }
                using (var request = UnityWebRequest.Get(endpoint + (language ? "/health" : "/")))
                {
                    request.timeout = 2;
                    if (language) request.SetRequestHeader("Authorization", "Bearer " + ApiKey);
                    yield return request.SendWebRequest();
                    if (request.result == UnityWebRequest.Result.Success && !server.HasExited)
                    {
                        if (language) { ChatReady = true; ChatStarting = false; }
                        else { SpeechReady = true; SpeechStarting = false; }
                        yield break;
                    }
                }
                yield return new WaitForSecondsRealtime(0.25f);
            }
            if (language && gpu && server != null)
            {
                UnityEngine.Debug.LogWarning("[Local AI] The language model did not start on the GPU; starting it on the CPU.\n"
                    + (error ?? "Startup timed out. " + server.Diagnostic));
                server.Dispose();
                chat = null;
                yield return StartServer(true, gpu: false);
                yield break;
            }
            Fail(language, error ?? "Startup timed out. " + server?.Diagnostic);
        }

        private void Update()
        {
            if (ChatReady && chat.HasExited) Fail(true, chat.Diagnostic);
            if (SpeechReady && speech.HasExited) Fail(false, speech.Diagnostic);
        }

        private void Fail(bool language, string diagnostic)
        {
            UnityEngine.Debug.LogWarning("[Local AI] " + (language ? "Language: " : "Speech: ") + diagnostic);
            if (language)
            {
                ChatStarting = ChatReady = false;
                ChatError = "The companion cannot understand words right now. Press Esc for the Follow me, Stop and Come here buttons.";
                chat?.Dispose();
                chat = null;
            }
            else
            {
                SpeechStarting = SpeechReady = false;
                SpeechError = "Voice recognition is unavailable. Press Enter to type an order.";
                speech?.Dispose();
                speech = null;
            }
        }

        private static bool OnWindows =>
            Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;

        // Windows runs the bundled engines. The macOS editor runs Homebrew's engines for development;
        // there is no macOS player build because Homebrew binaries are not redistributable.
        private static string ServerExecutable(bool language)
        {
            string name = language ? "llama-server" : "whisper-server";
            if (OnWindows) return Path.Combine(BundleRoot, "windows-x64", language ? "llama" : "whisper", name + ".exe");
            if (Application.platform != RuntimePlatform.OSXEditor)
                throw new NotSupportedException("The bundled AI requires Windows x64; the macOS editor uses Homebrew engines.");
            // The editor started from Unity Hub does not inherit the shell PATH: look in Homebrew's prefixes.
            foreach (string folder in new[] { "/opt/homebrew/bin", "/usr/local/bin" })
            {
                string path = Path.Combine(folder, name);
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException("Missing " + name + ". Install it with: brew install whisper.cpp llama.cpp", name);
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        private static string Quote(string path) => "\"" + path + "\"";
        private void OnApplicationQuit() => Shutdown();
        private void OnDestroy() { Shutdown(); if (instance == this) instance = null; }
        private void Shutdown()
        {
            StopAllCoroutines();
            chat?.Dispose(); chat = null;
            speech?.Dispose(); speech = null;
            ChatReady = SpeechReady = false;
        }

        private sealed class OwnedServer : IDisposable
        {
            private readonly Process process;
            private readonly ChildProcessJob job;
            private readonly object gate = new object();
            private string diagnostic = "Server exited before it was ready.";
            public bool HasExited => process.HasExited;
            public string Diagnostic { get { lock (gate) return diagnostic; } }
            public OwnedServer(string executable, string arguments)
            {
                // Job objects are Windows-only. On macOS the servers stop with Play mode, but an editor
                // crash can leave them running until they are ended manually.
                job = OnWindows ? new ChildProcessJob() : null;
                process = new Process
                {
                    StartInfo = new ProcessStartInfo(executable, arguments)
                    {
                        WorkingDirectory = Path.GetDirectoryName(executable),
                        UseShellExecute = false, CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    }
                };
                process.OutputDataReceived += Record;
                process.ErrorDataReceived += Record;
                try
                {
                    process.Start();
                    job?.Add(process);
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                }
                catch { Dispose(); throw; }
            }
            private void Record(object sender, DataReceivedEventArgs args)
            {
                if (string.IsNullOrWhiteSpace(args.Data)) return;
                lock (gate)
                {
                    diagnostic += "\n" + args.Data;
                    if (diagnostic.Length > 4096) diagnostic = diagnostic.Substring(diagnostic.Length - 4096);
                }
            }
            public void Dispose()
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                job?.Dispose();
                process.Dispose();
            }
        }
    }
}
