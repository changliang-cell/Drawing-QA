param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('antigravity-plugin', 'antigravity-skill', 'claude', 'codex', 'project')]
    [string]$Target,

    [string]$ProjectPath = '',

    [switch]$Force,

    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$PackageRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$SkillSrc = Join-Path $PackageRoot 'skills\drawing-audit-suite'

if (-not (Test-Path $SkillSrc)) {
    throw "找不到技能資料夾：$SkillSrc"
}

function Copy-TreeSafe {
    param(
        [string]$SourceDir,
        [string]$DestDir
    )
    if ($DryRun) {
        Write-Host "[DryRun] 將複製資料夾：$SourceDir -> $DestDir"
        return
    }
    if (Test-Path $DestDir) {
        Remove-Item -Path $DestDir -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $DestDir) | Out-Null
    Copy-Item -Path $SourceDir -Destination $DestDir -Recurse -Force
    Write-Host "[OK] 已安裝：$DestDir"
}

function Copy-FileSafe {
    param(
        [string]$SourceFile,
        [string]$DestFile,
        [bool]$AllowOverwrite = $false
    )
    if ((Test-Path $DestFile) -and (-not $AllowOverwrite)) {
        Write-Host "[SKIP] 目標已存在且未指定 -Force，保留現有檔案：$DestFile"
        return
    }
    if ($DryRun) {
        Write-Host "[DryRun] 將複製檔案：$SourceFile -> $DestFile"
        return
    }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $DestFile) | Out-Null
    Copy-Item -Path $SourceFile -Destination $DestFile -Force
    Write-Host "[OK] 已寫入：$DestFile"
}

switch ($Target) {
    'antigravity-plugin' {
        $dest = Join-Path $env:USERPROFILE '.gemini\config\plugins\drawing-audit-rules'
        if ($DryRun) {
            Write-Host "[DryRun] 將安裝完整 Plugin 套件至：$dest"
        } else {
            if (Test-Path $dest) { Remove-Item -Path $dest -Recurse -Force }
            New-Item -ItemType Directory -Force -Path $dest | Out-Null
            foreach ($item in @('plugin.json', 'AGENTS.md', 'GEMINI.md', 'CLAUDE.md', 'README.md', 'rules', 'skills')) {
                $srcPath = Join-Path $PackageRoot $item
                if (Test-Path $srcPath) {
                    Copy-Item -Path $srcPath -Destination (Join-Path $dest $item) -Recurse -Force
                }
            }
            Write-Host "[OK] 已安裝 Antigravity Plugin：$dest"
        }
    }
    'antigravity-skill' {
        $dest = Join-Path $env:USERPROFILE '.gemini\config\skills\drawing-audit-suite'
        Copy-TreeSafe -SourceDir $SkillSrc -DestDir $dest
    }
    'claude' {
        $dest = Join-Path $env:USERPROFILE '.claude\skills\drawing-audit-suite'
        Copy-TreeSafe -SourceDir $SkillSrc -DestDir $dest
    }
    'codex' {
        $dest = Join-Path $env:USERPROFILE '.codex\skills\drawing-audit-suite'
        Copy-TreeSafe -SourceDir $SkillSrc -DestDir $dest
    }
    'project' {
        if ([string]::IsNullOrWhiteSpace($ProjectPath)) {
            throw "選擇 -Target project 時必須提供 -ProjectPath 參數。"
        }
        $projRoot = (Resolve-Path $ProjectPath).Path
        $skillDest = Join-Path $projRoot '.agents\skills\drawing-audit-suite'
        Copy-TreeSafe -SourceDir $SkillSrc -DestDir $skillDest

        $agentsSrc = Join-Path $PackageRoot 'AGENTS.md'
        $agentsDest = Join-Path $projRoot 'AGENTS.md'
        Copy-FileSafe -SourceFile $agentsSrc -DestFile $agentsDest -AllowOverwrite $Force.IsPresent
    }
}

Write-Host "`n完成。若欲驗證規則檔格式，請執行："
Write-Host "  node `"$PackageRoot\skills\drawing-audit-suite\scripts\validate-rules.mjs`""
