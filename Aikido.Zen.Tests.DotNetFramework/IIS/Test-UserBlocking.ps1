$ErrorActionPreference = 'Stop'
$iis = Join-Path $env:ProgramFiles 'IIS Express'
$assemblies = Join-Path $PSScriptRoot '../../Aikido.Zen.DotNetFramework/bin/Release/net48'
$temp = [IO.Directory]::CreateTempSubdirectory('zen-iis-')
try {
    $site = Join-Path $temp.FullName 'site'
    Copy-Item "$PSScriptRoot/site" $site -Recurse
    $bin = New-Item "$site/bin" -ItemType Directory
    Copy-Item "$assemblies/*.dll" $bin

    foreach ($mode in 'Integrated', 'Classic') {
        $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
        $listener.Start()
        $port = $listener.LocalEndpoint.Port
        $listener.Stop()

        [xml]$config = Get-Content "$iis/config/templates/PersonalWebServer/applicationhost.config" -Raw
        $iisSite = $config.configuration.'system.applicationHost'.sites.site
        $iisSite.application.SetAttribute('applicationPool', "Clr4${mode}AppPool")
        $iisSite.application.virtualDirectory.physicalPath = $site
        $iisSite.bindings.binding.bindingInformation = ":${port}:localhost"
        $configPath = Join-Path $temp.FullName "$mode.config"
        $config.Save($configPath)

        $server = Start-Process "$iis/iisexpress.exe" -ArgumentList "/config:`"$configPath`" /site:WebSite1" -WindowStyle Hidden -PassThru
        try {
            $url = "http://localhost:$port/default.aspx"
            $deadline = [DateTime]::UtcNow.AddSeconds(30)
            do {
                if ($server.HasExited) { throw "$mode IIS Express exited with code $($server.ExitCode)" }
                try {
                    $allowed = Invoke-WebRequest "${url}?user=allowed" -SkipHttpErrorCheck -NoProxy -TimeoutSec 30
                    break
                } catch [System.Net.Http.HttpRequestException] {
                    if ([DateTime]::UtcNow -ge $deadline) { throw }
                    Start-Sleep -Milliseconds 200
                }
            } while ($true)
            if ($allowed.StatusCode -ne 200 -or $allowed.Content.Trim() -ne $mode) {
                throw "$mode expected the allowed user to reach the page, got $($allowed.StatusCode): $($allowed.Content)"
            }

            $blocked = Invoke-WebRequest "${url}?user=blocked" -SkipHttpErrorCheck -NoProxy -TimeoutSec 30
            $message = [Text.Encoding]::UTF8.GetString($blocked.RawContentStream.ToArray())
            if ($blocked.StatusCode -ne 403 -or $message -notlike '*User is blocked*') {
                throw "$mode expected Zen to block the user with 403, got $($blocked.StatusCode): $message"
            }
            Write-Host "$mode passed"
        } finally {
            if (!$server.HasExited) { $server.Kill() }
            $server.WaitForExit()
            $server.Dispose()
        }
    }
} finally {
    $temp.Delete($true)
}
