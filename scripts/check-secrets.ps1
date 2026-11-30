<#
.SYNOPSIS
    Проверка на секреты перед коммитом. Вызывается из .githooks/pre-commit.
.DESCRIPTION
    Проверяет проиндексированное (staged) содержимое файлов:
      - запрещённые пути: backups/, reports/raw/;
      - шаблоны токенов, ключей и секретных адресов календаря.
    Ложное срабатывание в конкретной строке подавляется комментарием `secret-scan: allow` в этой строке.
    Код выхода: 0 — чисто, 1 — найдены проблемы.
.PARAMETER All
    Проверить все отслеживаемые файлы рабочей копии, а не только staged.
#>
[CmdletBinding()]
param(
    [switch]$All
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$forbiddenPaths = @(
    '^backups/',
    '^reports/raw/'
)

$patterns = [ordered]@{
    'Приватный ключ'                  = '-----BEGIN [A-Z ]*PRIVATE KEY-----'
    'Токен GitHub'                    = '\b(gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{22,})\b'
    'Ключ Google API'                 = '\bAIza[0-9A-Za-z_\-]{35}\b'
    'Секрет OAuth-клиента Google'     = '\bGOCSPX-[A-Za-z0-9_\-]{20,}'
    'Refresh-токен Google'            = '\b1//0[A-Za-z0-9_\-]{30,}'
    'Секретный адрес iCal'            = 'calendar\.google\.com/calendar/ical/[^\s"''<>]+/private-[0-9a-f]{16,}'
    'Ключ AWS'                        = '\b(AKIA|ASIA)[0-9A-Z]{16}\b'
    'Токен Slack'                     = '\bxox[abposr]-[A-Za-z0-9\-]{10,}'
    'Ключ Anthropic'                  = '\bsk-ant-[A-Za-z0-9_\-]{20,}'
    'Ключ OpenAI'                     = '\bsk-(proj-)?[A-Za-z0-9_\-]{32,}'
    'Токен Telegram-бота'             = '\b\d{8,10}:[A-Za-z0-9_\-]{35}\b'
    'Bearer-токен'                    = '(?i)authorization\s*:\s*bearer\s+[A-Za-z0-9_\-\.=]{20,}'
    'Пароль/токен в присваивании'     = '(?i)\b(password|passwd|pwd|secret|token|api[_-]?key|client[_-]?secret)\b["'']?\s*[:=]\s*["''][^"''\s]{8,}["'']'
}

$repoRoot = (git rev-parse --show-toplevel).Trim()
Set-Location $repoRoot

if ($All) {
    $files = git ls-files
} else {
    $files = git diff --cached --name-only --diff-filter=ACMR
}
$files = @($files | Where-Object { $_ })

$problems = New-Object System.Collections.Generic.List[string]

foreach ($file in $files) {
    foreach ($fp in $forbiddenPaths) {
        if ($file -match $fp) {
            $problems.Add("$file : путь запрещён для коммита ($fp)")
        }
    }

    if ($All) {
        if (-not (Test-Path -LiteralPath $file)) { continue }
        $bytes = [IO.File]::ReadAllBytes((Join-Path $repoRoot $file))
    } else {
        # Содержимое из индекса, а не из рабочей копии
        $tmp = [IO.Path]::GetTempFileName()
        try {
            cmd /c "git show `":$file`" > `"$tmp`"" 2>$null
            $bytes = [IO.File]::ReadAllBytes($tmp)
        } finally {
            Remove-Item -LiteralPath $tmp -ErrorAction SilentlyContinue
        }
    }

    # Бинарные файлы пропускаем
    if ($bytes.Length -eq 0 -or [Array]::IndexOf($bytes, [byte]0) -ge 0) { continue }

    $text = [Text.Encoding]::UTF8.GetString($bytes)
    $lineNo = 0
    foreach ($line in ($text -split "`n")) {
        $lineNo++
        if ($line -match 'secret-scan: allow') { continue }
        foreach ($name in $patterns.Keys) {
            if ($line -match $patterns[$name]) {
                $problems.Add("${file}:$lineNo : $name")
            }
        }
    }
}

if ($problems.Count -gt 0) {
    Write-Host "Проверка на секреты: найдено $($problems.Count)" -ForegroundColor Red
    $problems | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }
    Write-Host "Секреты храним в диспетчере учётных данных Windows. Ложное срабатывание — комментарий 'secret-scan: allow' в строке."
    exit 1
}

Write-Host "Проверка на секреты: чисто ($($files.Count) файлов)"
exit 0
