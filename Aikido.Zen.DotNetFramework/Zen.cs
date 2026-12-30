using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web;
using Aikido.Zen.Core;
using Aikido.Zen.Core.Api;
using Aikido.Zen.Core.Helpers;
using Aikido.Zen.Core.Models;
using Aikido.Zen.DotNetFramework.Configuration;
using Aikido.Zen.DotNetFramework.HttpModules;
using CorePatcher = Aikido.Zen.Core.Sinks.Patcher;

namespace Aikido.Zen.DotNetFramework
{
    public class Zen
    {
        // we need to reference Harmony somewhere to ensure it is copied with our package
        private static HarmonyLib.Harmony harmony = new HarmonyLib.Harmony("reference");

        // Store the request context in HttpContext.Items, matching the ASP.NET request lifetime.
        // Sink lookups are best-effort through HttpContext.Current; detached work must carry
        // its own state, as the outbound request sink does. AsyncLocal was also tried, but it
        // was not reliable when BeginRequest, later request events, and EndRequest ran through
        // different execution flows, and it does not cover unrelated threads.
        internal const string ContextItemKey = "Aikido.Zen.Context";

        public static void Start()
        {
            // libzen_internals only available on 64
            if (!Environment.Is64BitProcess)
            {
                throw new PlatformNotSupportedException(
                    $"Aikido Zen does not support 32-bit processes. Detected process architecture: {RuntimeInformation.ProcessArchitecture}");
            }

            // initialize the options, this will ensure the environment variables are set
            AikidoConfiguration.Init();
            if (EnvironmentHelper.IsDisabled)
            {
                return;
            }

            AgentInfoHelper.SetTargetFramework(typeof(Zen).Assembly);
            // patch the sinks
            CorePatcher.PatchSinks(GetContext);
            // setup the agent
            if (Agent.Instance == null)
            {
                var reportingHttpClient = ApiClientHttpClientFactory.Create();
                var runtimeHttpClient = ApiClientHttpClientFactory.Create();
                var reportingApiClient = new ReportingAPIClient(reportingHttpClient);
                var runtimeApiClient = new RuntimeAPIClient(runtimeHttpClient);
                var zenApi = new ZenApi(reportingApiClient, runtimeApiClient);
                Agent.NewInstance(zenApi);
            }
            // making sure the http modules are installed
            CheckModules();
            var agent = Agent.Instance;
            agent.Start();
            if (!string.IsNullOrEmpty(EnvironmentHelper.Token))
            {
                var applicationType = HttpContext.Current.ApplicationInstance.GetType();
                agent.PackageTracker.Start(assembly => AssemblyToPackageMatcher.Resolve(assembly, applicationType));
            }
            EnvironmentHelper.ReportValues();
        }

        // User tracking is opt-in. Do not infer an identity from HttpContext.
        internal static Func<HttpContext, User> SetUserAction { get; set; } = _ => null;

        internal static Func<HttpContext, string> SetRateLimitGroupAction { get; set; } = _ => string.Empty;

        public static void SetUser(Func<HttpContext, User> setUser)
        {
            SetUserAction = setUser;
        }

        public static void SetRateLimitGroup(Func<HttpContext, string> setRateLimitGroup)
        {
            SetRateLimitGroupAction = setRateLimitGroup ?? (_ => string.Empty);
        }

        public static void Track(string eventName)
        {
            if (EnvironmentHelper.IsDisabled || string.IsNullOrEmpty(EnvironmentHelper.Token))
            {
                return;
            }

            try
            {
                Agent.Instance.SendCustomEvent(eventName, GetContext());
            }
            catch (Exception ex)
            {
                LogHelper.DebugLog(Agent.Logger, ex, "Failed to track custom event");
            }
        }

        private static HttpApplication GetApplicationInstanceOrThrow()
        {
            var applicationInstance = HttpContext.Current?.ApplicationInstance;
            if (applicationInstance == null)
            {
                const string message = "Aikido.Zen.DotNetFramework must run inside an ASP.NET (System.Web) application; HttpContext.Current is null. If you are on ASP.NET Core, use Aikido.Zen.DotNetCore instead.";
                LogHelper.ErrorLog(Agent.Logger, message);
                throw new InvalidOperationException(message);
            }

            return applicationInstance;
        }

        public static Context GetContext()
        {
            return HttpContext.Current?.Items[ContextItemKey] as Context;
        }

        public static User GetUser()
        {
            return GetContext()?.User;
        }

        internal static void SetCurrentContext(Context context)
        {
            if (HttpContext.Current != null)
            {
                HttpContext.Current.Items[ContextItemKey] = context;
            }
        }

        internal static void ClearCurrentContext()
        {
            if (HttpContext.Current != null)
            {
                HttpContext.Current.Items.Remove(ContextItemKey);
            }
        }

        internal static void CheckModules()
        {
            var applicationInstance = GetApplicationInstanceOrThrow();
            var isContextModuleInstalled = applicationInstance.Modules.AllKeys.Any(key => key.Contains("Aikido.Zen.DotNetFramework.HttpModules.ContextModule"));
            var isBlockingModuleInstalled = applicationInstance.Modules.AllKeys.Any(key => key.Contains("Aikido.Zen.DotNetFramework.HttpModules.BlockingModule"));

            if (!isContextModuleInstalled)
            {
                LogHelper.DebugLog(Agent.Logger, "Aikido.Zen.DotNetFramework.HttpModules.ContextModule is not installed, try calling Zen.Init() from inside the Global.asax.cs public override void Init() method or register the module in your web.config.");
            }
            if (!isBlockingModuleInstalled)
            {
                LogHelper.DebugLog(Agent.Logger, "Aikido.Zen.DotNetFramework.HttpModules.BlockingModule is not installed, try calling Zen.Init() from inside the Global.asax.cs public override void Init() method or register the module in your web.config.");
            }
        }

        internal static void RegisterModules()
        {
            LogHelper.DebugLog(Agent.Logger, "Registering Zen modules");
            var contextModule = new ContextModule();
            var blockingModule = new BlockingModule();
            var applicationInstance = GetApplicationInstanceOrThrow();
            try
            {
                contextModule.Init(applicationInstance);
                blockingModule.Init(applicationInstance);
            }
            catch (Exception ex)
            {
                LogHelper.ErrorLog(Agent.Logger, "Error initializing Zen modules: " + ex.Message);
                throw;
            }
        }


        public static void Init()
        {
            LogHelper.DebugLog(Agent.Logger, "Initializing the Zen modules manually");
            RegisterModules();
        }

        /// <summary>
        /// Gets the current status of the Aikido Zen agent, including heartbeat reporting status.
        /// This method provides a snapshot of the agent's communication status with the Zen API.
        /// </summary>
        /// <returns>
        /// An <see cref="AgentStatus"/> object containing the current status information, including:
        /// - Heartbeat reporting status indicating whether the agent is successfully communicating with the Zen API
        /// - Success/failure state of recent API communications
        /// - Whether heartbeat reports have expired or are current
        /// </returns>
        public static AgentStatus Status()
        {
            return Agent.Instance?.GetCurrentStatus();
        }
    }
}
