[CmdletBinding()]
param(
    [string]$SqlServer = "$env:COMPUTERNAME\SQLEXPRESS",
    [string]$Database = 'HireFlow_Dev',
    [switch]$Migrate,
    [switch]$SeedDemo,
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$backend = Join-Path $root 'backend'
$frontend = Join-Path $root 'frontend\hireflow-web'
$dotnet = (Get-Command dotnet.exe).Source
$npm = (Get-Command npm.cmd).Source
$started = @()
$previousEnvironment = @{}
$locationPushed = $false

function Invoke-SetupCommand {
    param([string]$Executable, [string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Executable $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

function Wait-ForHttp {
    param([string]$Url, [System.Diagnostics.Process]$Process)
    $deadline = (Get-Date).AddMinutes(3)
    do {
        if ($Process.HasExited) {
            throw "The process serving $Url exited with code $($Process.ExitCode). Check the server output above."
        }
        try {
            $request = [System.Net.WebRequest]::Create($Url)
            $request.Proxy = $null
            $request.Timeout = 3000
            $response = $request.GetResponse()
            try { if ($response.StatusCode -eq 200) { return } }
            finally { $response.Dispose() }
        }
        catch {
            Start-Sleep -Seconds 1
        }
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for $Url. Check the server output above."
}

try {
    foreach ($port in 4200, 5058) {
        if (Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue) {
            throw "Port $port is already in use. Stop the process using it and rerun this script."
        }
    }

    $connection = [System.Data.SqlClient.SqlConnectionStringBuilder]::new()
    $connection['Data Source'] = $SqlServer
    $connection['Initial Catalog'] = $Database
    $connection['Integrated Security'] = $true
    $connection['Encrypt'] = $true
    $connection['TrustServerCertificate'] = $true

    $keyBytes = New-Object byte[] 32
    $random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($keyBytes) } finally { $random.Dispose() }
    $defaults = @{
        ConnectionStrings__HireFlow = $connection.ConnectionString
        Auth__SigningKey = [Convert]::ToBase64String($keyBytes)
        Email__Host = '127.0.0.1'
        Email__Username = 'hireflow-local'
        Email__Password = [Guid]::NewGuid().ToString('N')
    }

    foreach ($setting in $defaults.GetEnumerator()) {
        $current = [Environment]::GetEnvironmentVariable($setting.Key, 'Process')
        if ([string]::IsNullOrWhiteSpace($current)) {
            $previousEnvironment[$setting.Key] = $current
            [Environment]::SetEnvironmentVariable($setting.Key, $setting.Value, 'Process')
        }
    }

    if ($SeedDemo) {
        $previousEnvironment['Seed__Enabled'] = [Environment]::GetEnvironmentVariable('Seed__Enabled', 'Process')
        $env:Seed__Enabled = 'true'
    }

    if ($Migrate) {
        Push-Location $backend
        $locationPushed = $true
        Invoke-SetupCommand $dotnet @('tool', 'restore')
        Invoke-SetupCommand $dotnet @('ef', 'database', 'update', '--project', 'src/HireFlow.Infrastructure', '--startup-project', 'src/HireFlow.API')
        Pop-Location
        $locationPushed = $false
    }

    if (!(Test-Path (Join-Path $frontend 'node_modules\.bin\ng.cmd'))) {
        Push-Location $frontend
        $locationPushed = $true
        Invoke-SetupCommand $npm @('ci')
        Pop-Location
        $locationPushed = $false
    }

    $api = Start-Process $dotnet -ArgumentList 'run --project src/HireFlow.API --launch-profile http' -WorkingDirectory $backend -NoNewWindow -PassThru
    $started += $api
    Wait-ForHttp 'http://localhost:5058/health/ready' $api

    $web = Start-Process $env:ComSpec -ArgumentList '/d /c npm.cmd start -- --host localhost --port 4200' -WorkingDirectory $frontend -NoNewWindow -PassThru
    $started += $web
    Wait-ForHttp 'http://localhost:4200' $web

    if ($Check) {
        Write-Host 'API readiness and frontend HTTP checks passed.'
        return
    }

    Write-Host 'HireFlow is ready at http://localhost:4200. API health: http://localhost:5058/health/ready. Press Ctrl+C to stop.'
    while (!$api.HasExited -and !$web.HasExited) {
        Start-Sleep -Seconds 1
    }
    throw 'A HireFlow server stopped. Check its output above.'
}
finally {
    foreach ($process in $started) {
        if (!$process.HasExited) {
            & taskkill.exe /PID $process.Id /T /F 2>&1 | Out-Null
        }
    }
    foreach ($setting in $previousEnvironment.GetEnumerator()) {
        [Environment]::SetEnvironmentVariable($setting.Key, $setting.Value, 'Process')
    }
    if ($locationPushed) { Pop-Location }
}
