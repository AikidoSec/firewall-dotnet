<%@ Application Language="C#" %>
<script runat="server">
    void Application_Start()
    {
        Aikido.Zen.Core.Agent.Instance.Context.Config.UpdateBlockedUsers(new[] { "blocked" });
        Aikido.Zen.DotNetFramework.Zen.SetUser(context =>
            new Aikido.Zen.Core.Models.User(context.Request.QueryString["user"], "Test User"));
    }
</script>
