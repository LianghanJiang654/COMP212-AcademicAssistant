$ErrorActionPreference = 'Stop'
$solutionRoot = Split-Path -Parent $PSScriptRoot
Push-Location $solutionRoot

function Invoke-DotNet {
    param(
        [Parameter(Mandatory = $true)]
        [string[]] $Arguments,
        [Parameter(Mandatory = $true)]
        [string] $Step
    )

    Write-Host "== $Step ==" -ForegroundColor Cyan
    & dotnet @Arguments
    $exitCode = $LASTEXITCODE
    if ($exitCode -ne 0) {
        throw "'$Step' failed with dotnet exit code $exitCode. Later steps were not run."
    }
}

try {
    Invoke-DotNet -Arguments @('--version') -Step '.NET SDK'

    # The solution targets .NET 10, so SDK 10.0.100 or newer is required.
    $sdkVersion = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0) {
        throw 'Unable to determine the installed .NET SDK version.'
    }
    $parsedSdk = [version]$sdkVersion
    if ($parsedSdk.Major -lt 10) {
        throw ".NET SDK 10.0 or newer is required. Detected $sdkVersion."
    }

    Invoke-DotNet -Arguments @('restore', '.\COMP212.AcademicAssistant.sln') -Step 'Restore'
    Invoke-DotNet -Arguments @('build', '.\COMP212.AcademicAssistant.sln', '--configuration', 'Release', '--no-restore') -Step 'Release build'
    Invoke-DotNet -Arguments @('run', '--project', '.\tests\AcademicAssistant.SmokeTests\AcademicAssistant.SmokeTests.csproj', '--configuration', 'Release', '--no-build') -Step 'Grade calculator smoke tests'
    Invoke-DotNet -Arguments @('run', '--project', '.\tests\AcademicAssistant.DemoLogicTests\AcademicAssistant.DemoLogicTests.csproj', '--configuration', 'Release', '--no-build') -Step 'Search / answer demo logic tests'
    Invoke-DotNet -Arguments @('run', '--project', '.\tests\AcademicAssistant.IntegrationTests\AcademicAssistant.IntegrationTests.csproj', '--configuration', 'Release', '--no-build') -Step 'Live provider adapter contract tests'

    Invoke-DotNet -Arguments @('run', '--project', '.\tests\AcademicAssistant.AgentTests\AcademicAssistant.AgentTests.csproj', '--configuration', 'Release') -Step 'Agent Framework tests'

    Write-Host 'PASS: Restore, Release build, and all four test projects completed successfully. SQL Server connectivity is checked separately with the integration tool.' -ForegroundColor Green
}
catch {
    Write-Host "FAIL: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
finally {
    Pop-Location
}
