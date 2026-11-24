[CmdletBinding()]
param(
    [ValidateRange(1, 2147483647)][int]$Seconds = 900,
    [string[]]$Targets = @(),
    [ValidateSet('libfuzzer', 'mutate')][string]$Mode = 'libfuzzer',
    [int]$Seed = 1
)
$ErrorActionPreference = 'Stop'
$fuzzRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$repoRoot = [IO.Path]::GetFullPath((Join-Path $fuzzRoot '../..'))
$workRoot = Join-Path $fuzzRoot 'work'
$bin = Join-Path $workRoot 'bin'

function Assert-WorkPath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (!$full.StartsWith($workRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Output outside tools/Fuzz/work: $full"
    }
    for ($entry = $full; $entry; $entry = [IO.Path]::GetDirectoryName($entry)) {
        if ((Test-Path -LiteralPath $entry) -and ((Get-Item -LiteralPath $entry -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Reparse point in output path: $entry"
        }
    }
    return $full
}

# Windows CreateProcess quoting, including trailing backslashes and embedded quotes.
function Quote-Argument([string]$Value) {
    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    return '"' + [regex]::Replace($escaped, '(\\+)$', '$1$1') + '"'
}

function Invoke-Bounded([string]$File, [string[]]$Arguments, [int]$Limit, [string]$Log, [string]$Directory = $fuzzRoot) {
    $Log = Assert-WorkPath $Log
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $File
    $info.Arguments = ($Arguments | ForEach-Object { Quote-Argument $_ }) -join ' '
    $info.WorkingDirectory = $Directory
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $info
    [void]$process.Start()
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $timedOut = $false
    try {
        while (!$process.WaitForExit(500)) {
            if ($watch.Elapsed.TotalSeconds -ge $Limit) { $timedOut = $true; break }
        }
    } finally {
        if (!$process.HasExited) {
            # Windows PowerShell 5.1 lacks Process.Kill(entireProcessTree).
            & "$env:SystemRoot/System32/taskkill.exe" /PID $process.Id /T /F 2>&1 | Out-Null
            [void]$process.WaitForExit(5000)
        }
    }
    $output = $stdout.GetAwaiter().GetResult()
    $errors = $stderr.GetAwaiter().GetResult()
    [IO.File]::WriteAllText($Log, $output + "`n" + $errors)
    $code = $process.ExitCode
    $process.Dispose()
    if ($timedOut) { throw "Stopped command after $Limit seconds. See $Log" }
    return [pscustomobject]@{ ExitCode = $code; Text = $output + "`n" + $errors }
}

[void](New-Item -ItemType Directory -Force -Path (Assert-WorkPath $bin))
$ambient = Assert-WorkPath (Join-Path $workRoot 'runtime-temp')
[void](New-Item -ItemType Directory -Force -Path $ambient)
$oldTemp = $env:TEMP; $oldTmp = $env:TMP
$oldOut = $env:YRK_FUZZ_OUT
try {
    $env:TEMP = $ambient; $env:TMP = $ambient
    # Force fresh, uninstrumented copies (an earlier libfuzzer run may have instrumented them).
    foreach ($stale in @('Yrk.PdfStudio.Core.dll', 'YrkEasyPdf.dll')) { Remove-Item -LiteralPath (Assert-WorkPath (Join-Path $bin $stale)) -Force -ErrorAction SilentlyContinue }
    $build = Invoke-Bounded 'dotnet' @('build', 'tools/Fuzz/Yrk.Fuzz.csproj', '-c', 'Release',
        '-p:OutDir=D:/Software Project/YRK-PDF/tools/Fuzz/work/bin/', '-p:RunAnalyzers=false', '-v:m', '-nodeReuse:false') 175 (Join-Path $workRoot 'build.log') $repoRoot
    if ($build.ExitCode -ne 0) { throw "Build failed. See work/build.log`n$($build.Text)" }

    # Always rebuild pristine copies before instrumentation. Restore a copy if instrumentation fails.
    $instrumentLog = Join-Path $workRoot 'instrumentation.log'
    [IO.File]::WriteAllText($instrumentLog, '')
    # Instrumented assemblies need libFuzzer's shared coverage map, so mutate mode keeps the pristine ones.
    if ($Mode -eq 'libfuzzer') { foreach ($name in @('Yrk.PdfStudio.Core.dll', 'YrkEasyPdf.dll')) {
        $assembly = Assert-WorkPath (Join-Path $bin $name)
        $pristine = Assert-WorkPath (Join-Path $workRoot ($name + '.pristine'))
        Copy-Item -LiteralPath $assembly -Destination $pristine -Force
        $result = Invoke-Bounded 'dotnet' @('tool', 'run', 'sharpfuzz', $assembly) 175 (Join-Path $workRoot ($name + '.instrument.log'))
        if ($result.ExitCode -ne 0) {
            Copy-Item -LiteralPath $pristine -Destination $assembly -Force
            [IO.File]::AppendAllText($instrumentLog, "SKIP $name (exit $($result.ExitCode))`n$($result.Text)`n")
        } else { [IO.File]::AppendAllText($instrumentLog, "OK $name`n$($result.Text)`n") }
    } }

    $dll = Join-Path $bin 'Yrk.Fuzz.dll'
    $listed = Invoke-Bounded 'dotnet' @($dll, 'list') 20 (Join-Path $workRoot 'targets.log')
    if ($listed.ExitCode -ne 0) { throw 'Cannot list targets.' }
    $all = @($listed.Text -split '\r?\n' | Where-Object { $_ -match '^[a-z][a-z-]*$' })
    if (!$Targets.Count) { $Targets = $all }
    foreach ($target in $Targets) { if ($target -cnotin $all) { throw "Unknown target: $target" } }
    $driver = Join-Path $fuzzRoot '.tools/libfuzzer-dotnet-windows.exe'
    if ($Mode -eq 'libfuzzer') {
        $expected = '17af5b3f6ff4d2c57b44b9a35c13051b570eb66f0557d00015df3832709050bf'
        if ((Get-FileHash -LiteralPath $driver -Algorithm SHA256).Hash -ine $expected) { throw 'libfuzzer SHA256 mismatch.' }
    }
    $summary = Join-Path $workRoot 'summary.txt'
    [IO.File]::WriteAllText($summary, "mode=$Mode seed=$Seed seconds-per-target=$Seconds`ntarget exec abnormal unique-inputs status`n")
    foreach ($target in $Targets) {
        $output = Assert-WorkPath (Join-Path $workRoot $target)
        $corpus = Assert-WorkPath (Join-Path $output 'corpus')
        $crashes = Assert-WorkPath (Join-Path $output 'crashes')
        [void](New-Item -ItemType Directory -Force -Path $corpus, $crashes)
        $seeds = @(Get-ChildItem -LiteralPath (Join-Path $fuzzRoot "seeds/$target") -File)
        if (!$seeds.Count) { throw "No seeds for $target; run gen-seeds first." }
        foreach ($file in $seeds) { Copy-Item -LiteralPath $file.FullName -Destination (Assert-WorkPath (Join-Path $corpus $file.Name)) -Force }
        $env:YRK_FUZZ_OUT = $output; $env:YRK_FUZZ_TARGET = $target
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $exec = 0L; $abnormal = 0L; $part = 0; $status = 'ok'
        # Split long campaigns into <=120s processes; no command may run for three minutes.
        while ($watch.Elapsed.TotalSeconds -lt $Seconds) {
            $budget = [Math]::Min(120, [Math]::Max(1, [Math]::Ceiling($Seconds - $watch.Elapsed.TotalSeconds)))
            $partSeed = [int](($Seed + [long]$part) % [int]::MaxValue)
            $part++
            $log = Join-Path $output ("$Mode-$part.log")
            if ($Mode -eq 'mutate') {
                $result = Invoke-Bounded 'dotnet' @($dll, 'mutate', $target, '--seconds', "$budget", '--seed', "$partSeed", '--corpus', $corpus, '--out', $output) ([int]$budget + 25) $log
                if ($result.ExitCode -ne 0) { $status = "infrastructure:$($result.ExitCode)"; break }
                $stats = Get-Content -LiteralPath (Join-Path $output 'stats.json') -Raw | ConvertFrom-Json
                $exec += $stats.exec; $abnormal += $stats.crashes
            } else {
                $counter = Join-Path $output 'exec-count.txt'
                [IO.File]::WriteAllText($counter, '0')
                $result = Invoke-Bounded $driver @("--target_path=$(Join-Path $bin 'Yrk.Fuzz.exe')", "--target_arg=libfuzzer",
                    "-max_total_time=$budget", '-timeout=10', '-rss_limit_mb=2048', '-max_len=1048576', "-seed=$partSeed",
                    '-print_final_stats=1', "-artifact_prefix=$crashes/", $corpus) ([int]$budget + 25) $log
                $done = [long](Get-Content -LiteralPath $counter -Raw)
                $exec += $done
                if ($result.ExitCode -ne 0) {
                    if ($done -eq 0) { $status = "infrastructure:$($result.ExitCode)"; break }
                    $abnormal++
                    $current = Join-Path $output 'current'
                    if (Test-Path -LiteralPath $current) {
                        $hash = (Get-FileHash -LiteralPath $current -Algorithm SHA256).Hash
                        $saved = Assert-WorkPath (Join-Path $crashes $hash)
                        Copy-Item -LiteralPath $current -Destination $saved -Force
                        [IO.File]::AppendAllText($saved + '.txt', "driver-exit=$($result.ExitCode) log=$log`n$($result.Text)`n")
                    }
                }
            }
        }
        $unique = @(Get-ChildItem -LiteralPath $crashes -File | Where-Object { $_.Name -cmatch '^[A-F0-9]{64}$' }).Count
        $line = "$target $exec $abnormal $unique $status"
        [IO.File]::AppendAllText($summary, $line + "`n")
        Write-Output $line
        if ($status -ne 'ok') { throw "Campaign failed: $line. See $log" }
    }
} finally {
    $env:TEMP = $oldTemp; $env:TMP = $oldTmp
    $env:YRK_FUZZ_OUT = $oldOut; $env:YRK_FUZZ_TARGET = $null
}
