# check-language.ps1 —— 语言词条检查（源码 → lang\*.json）
#
# 用法：powershell -ExecutionPolicy Bypass -File tools\check-language.ps1
#
# 检查项：
#   1. 源码里 LanguageText.T(...) / 命令表的 UsageKey、DescriptionKey、ExtraHelpKeys 用到的键，
#      必须在 lang\zh.json 与 lang\en.json 里存在（两边都缺 = FAIL，只缺一边 = WARN）。
#   2. lang 目录下每个 JSON：version 必须为 1；重复键、空值、非法 JSON 一律 FAIL；
#      各基础语言的键集必须一致，同一个键的 {N} 占位符集合也必须一致。
#   3. 乱码哨兵（无 BOM 时 Roslyn 按 GBK 读源码会产生的典型乱码）：只扫 .cs。
#      .json 由加载器按 UTF-8 读取，且正常译文也可能含这些字（如繁中 Boiler Room 的用字含 U+934B），扫它只会误报。
#
# 约定：LanguageText.T(...) 调用里出现的**第一个字符串字面量**就是键。
# 这是本仓库的写法约定（键总是第一个字面量），检查器据此提取。

$ErrorActionPreference = 'Stop'

$fail = 0
$warn = 0

function Fail($msg) {
    Write-Host ("  FAIL  " + $msg) -ForegroundColor Red
    $script:fail++
}

function Warn($msg) {
    Write-Host ("  WARN  " + $msg) -ForegroundColor Yellow
    $script:warn++
}

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$utf8 = New-Object System.Text.UTF8Encoding($false)

$csFiles = @(Get-ChildItem -Path $root -Recurse -Include *.cs -File |
    Where-Object { $_.FullName -notmatch '\\obj\\|\\bin\\' })

# ══════════════════ 1. 源码用到的键 ══════════════════

Write-Host "[1/3] 扫描源码用到的语言键"
$used = @{}
foreach ($f in $csFiles) {
    $text = [System.IO.File]::ReadAllText($f.FullName, $utf8)

    # [^";]* 不跨语句：没有字面量键的调用（如 T(id, def.UsageKey)）不会误取后面的字符串。
    foreach ($m in [regex]::Matches($text, 'LanguageText\.T\([^";]*"([^"]+)"', 'Singleline')) {
        $used[$m.Groups[1].Value] = $f.Name
    }

    foreach ($m in [regex]::Matches($text, '(?:UsageKey|DescriptionKey)\s*=\s*"([^"]+)"')) {
        $used[$m.Groups[1].Value] = $f.Name
    }

    foreach ($m in [regex]::Matches($text, 'ExtraHelpKeys\s*=\s*new\[\]\s*\{([^}]*)\}')) {
        foreach ($k in [regex]::Matches($m.Groups[1].Value, '"([^"]+)"')) {
            $used[$k.Groups[1].Value] = $f.Name
        }
    }
}
Write-Host ("  共 " + $used.Count + " 个键，来自 " + $csFiles.Count + " 个 .cs 文件")

# ══════════════════ 2. JSON 文件 ══════════════════

Write-Host "[2/3] 检查 lang\*.json（版本 / 重复键 / 空值）"
$langRoot = Join-Path $root 'lang'
$jsonFiles = @()
if (Test-Path $langRoot) {
    $jsonFiles = @(Get-ChildItem -Path $langRoot -Recurse -Include *.json -File)
}
if ($jsonFiles.Count -eq 0) {
    Fail "没有找到任何语言文件（lang\*.json）"
}

$tables = @{}
$baseTables = @{}

# 逐字符扫描 JSON：ConvertFrom-Json 会把重复键静默合并成最后一个，必须自己看原始 token。
function Get-JsonIssues([string]$path) {
    $issues = New-Object System.Collections.Generic.List[string]
    $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $n = $text.Length
    $i = 0
    $stack = New-Object System.Collections.Stack

    while ($i -lt $n) {
        $c = $text[$i]

        if ([char]::IsWhiteSpace($c)) {
            $i++
            continue
        }

        if ($c -eq '"') {
            $sb = New-Object System.Text.StringBuilder
            $i++
            while ($i -lt $n) {
                $ch = $text[$i]
                if ($ch -eq [char]92) {
                    if ($i + 1 -lt $n) {
                        [void]$sb.Append($ch).Append($text[$i + 1])
                    }
                    $i += 2
                    continue
                }
                if ($ch -eq '"') {
                    $i++
                    break
                }
                [void]$sb.Append($ch)
                $i++
            }

            $value = $sb.ToString()
            $top = $null
            if ($stack.Count -gt 0) { $top = $stack.Peek() }

            $isKey = ($top -ne $null -and $top.Kind -eq 'object' -and $top.ExpectKey)
            if ($isKey) {
                if ($top.Keys.ContainsKey($value)) {
                    $issues.Add("重复键「" + $value + "」")
                } else {
                    $top.Keys[$value] = $true
                }
                $top.PendingKey = $value
                $top.ExpectKey = $false
            } else {
                if ($top -ne $null -and $top.Kind -eq 'object') {
                    if ($value.Length -eq 0) {
                        $issues.Add("空值（键「" + $top.PendingKey + "」）")
                    }
                    $top.ExpectKey = $true
                }
            }
            continue
        }

        switch ([string]$c) {
            '{' {
                $stack.Push(@{ Kind = 'object'; Keys = @{}; ExpectKey = $true; PendingKey = $null })
                $i++
            }
            '[' {
                $stack.Push(@{ Kind = 'array'; Keys = @{}; ExpectKey = $false; PendingKey = $null })
                $i++
            }
            '}' {
                if ($stack.Count -gt 0) { [void]$stack.Pop() }
                if ($stack.Count -gt 0 -and $stack.Peek().Kind -eq 'object') { $stack.Peek().ExpectKey = $true }
                $i++
            }
            ']' {
                if ($stack.Count -gt 0) { [void]$stack.Pop() }
                if ($stack.Count -gt 0 -and $stack.Peek().Kind -eq 'object') { $stack.Peek().ExpectKey = $true }
                $i++
            }
            ':' { $i++ }
            ',' {
                if ($stack.Count -gt 0 -and $stack.Peek().Kind -eq 'object') { $stack.Peek().ExpectKey = $true }
                $i++
            }
            default {
                # 数字 / true / false / null：读到分隔符为止。
                $j = $i
                while ($j -lt $n -and -not [char]::IsWhiteSpace($text[$j]) -and @(',', '}', ']') -notcontains ([string]$text[$j])) {
                    $j++
                }
                if ($stack.Count -gt 0 -and $stack.Peek().Kind -eq 'object') { $stack.Peek().ExpectKey = $true }
                $i = $j
            }
        }
    }

    return $issues
}

foreach ($f in $jsonFiles) {
    $name = $f.FullName.Replace($root + '\', '')
    try {
        $doc = Get-Content $f.FullName -Encoding UTF8 -Raw | ConvertFrom-Json
    } catch {
        Fail ($name + " 不是合法 JSON：" + $_.Exception.Message)
        continue
    }

    if ($doc.version -ne 1) {
        Fail ($name + " 的 version 为 " + $doc.version + "（只支持 1）")
    }

    $code = [System.IO.Path]::GetFileNameWithoutExtension($f.Name)
    # custom 目录里的文件名是任意的，语言由文件内的 language 字段决定，不做文件名比对。
    $isCustom = $f.Directory.Name -eq 'custom'
    if (-not $isCustom -and -not [string]::IsNullOrEmpty($doc.language) -and -not $doc.language.Equals($code, [System.StringComparison]::OrdinalIgnoreCase)) {
        Warn ($name + " 声明 language=" + $doc.language + "，与文件名 " + $code + " 不一致")
    }

    if ($doc.entries -eq $null) {
        Fail ($name + " 缺少 entries")
        continue
    }

    $tableCode = $code
    if ($isCustom) {
        if ([string]::IsNullOrEmpty($doc.language)) {
            Warn ($name + " 缺少 language 字段，运行期会跳过")
            continue
        }
        $tableCode = $doc.language
    }

    if (-not $tables.ContainsKey($tableCode)) {
        $tables[$tableCode] = @{}
    }
    foreach ($p in $doc.entries.PSObject.Properties) {
        $tables[$tableCode][$p.Name] = $p.Value
    }

    if (-not $isCustom) {
        if (-not $baseTables.ContainsKey($code)) {
            $baseTables[$code] = @{}
        }
        foreach ($p in $doc.entries.PSObject.Properties) {
            $baseTables[$code][$p.Name] = $p.Value
        }
    }

    foreach ($issue in (Get-JsonIssues $f.FullName)) {
        Fail ($name + "：" + $issue)
    }
}

foreach ($required in @('zh', 'en')) {
    if (-not $tables.ContainsKey($required)) {
        Fail ("缺少基础语言文件 lang\" + $required + ".json")
    }
}

# 键存在性：两边都缺才算 FAIL，只缺一边是译文缺口。
foreach ($pair in $used.GetEnumerator()) {
    $key = $pair.Key
    $missing = @()
    foreach ($code in @('zh', 'en')) {
        if ($tables.ContainsKey($code) -and -not $tables[$code].ContainsKey($key)) {
            $missing += $code
        }
    }

    if ($missing.Count -ge 2) {
        Fail ("键「" + $key + "」在 zh / en 里都不存在（用于 " + $pair.Value + "）")
    } elseif ($missing.Count -eq 1) {
        Warn ("键「" + $key + "」缺少 " + $missing[0] + " 译文（用于 " + $pair.Value + "）")
    }
}

# 基础语言之间必须键集一致、占位符一致（以 zh 为基准；zh 缺时以第一个语言为基准）。
$baseCodes = @($baseTables.Keys | Sort-Object)
if ($baseCodes.Count -gt 0) {
    $anchor = if ($baseTables.ContainsKey('zh')) { 'zh' } else { $baseCodes[0] }
    $anchorKeys = @($baseTables[$anchor].Keys | Sort-Object)

    foreach ($code in $baseCodes) {
        if ($code -eq $anchor) { continue }
        foreach ($d in (Compare-Object $anchorKeys @($baseTables[$code].Keys | Sort-Object))) {
            if ($d.SideIndicator -eq '<=') {
                Fail ("键「" + $d.InputObject + "」缺少 " + $code + " 译文（" + $anchor + " 有）")
            } else {
                Fail ("键「" + $d.InputObject + "」只存在于 " + $code)
            }
        }
    }

    foreach ($key in $anchorKeys) {
        $signature = $null
        $signatureCode = $null
        foreach ($code in $baseCodes) {
            if (-not $baseTables[$code].ContainsKey($key)) { continue }
            $ph = (@([regex]::Matches([string]$baseTables[$code][$key], '\{\d+\}') |
                ForEach-Object { $_.Value }) | Sort-Object -Unique) -join ','
            if ($null -eq $signature) {
                $signature = $ph
                $signatureCode = $code
            } elseif ($ph -ne $signature) {
                Fail ("键「" + $key + "」占位符不一致：" + $signatureCode + "=[" + $signature + "]，" + $code + "=[" + $ph + "]")
            }
        }
    }
}

# ══════════════════ 3. 乱码哨兵 ══════════════════

Write-Host "[3/3] 乱码哨兵"
# 用码点构造，避免本脚本自己被扫到（verify.ps1 会检查除自己以外的所有 .ps1）。
$sentinels = @([char]0x934B, [char]0x6FE1, [char]0x951F)
# 只扫源码：JSON 的合法译文可能包含这些汉字（0.1.18 繁中 Boiler Room 名就含 U+934B）。
$scan = @($csFiles)
foreach ($f in $scan) {
    $text = [System.IO.File]::ReadAllText($f.FullName, $utf8)
    foreach ($s in $sentinels) {
        if ($text.Contains([string]$s)) {
            Fail ($f.Name + " 含乱码哨兵 U+" + ([int]$s).ToString('X4'))
        }
    }
}

# ══════════════════ 汇总 ══════════════════

if ($fail -gt 0) {
    Write-Host ("check-language FAIL：" + $fail + " 项失败，" + $warn + " 项警告") -ForegroundColor Red
    exit 1
}

Write-Host ("check-language PASS（" + $warn + " 项警告）") -ForegroundColor Green
