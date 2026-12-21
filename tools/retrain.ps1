# Adapts the letter model to the recorded hand again, including what everyday use has picked up,
# and puts it where Nazure looks for this person's own model (%LOCALAPPDATA%\Nazure). Then choose
# 「設定を読み直す」 in the tray menu (or restart the app). Needs the training data in _data (not in git).
#
#   powershell -File tools\retrain.ps1 [-Weight 0.35] [-Threshold 0.97]
param(
    [double]$Weight = 0.35,
    [double]$Threshold = 0.98,
    # 文字ごとの基準（v9、12/21：0.98、C だけ 0.95 で普段の誤作動 1 時間 1.9 回）
    [string]$PerLetter = "letterC=0.95"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
# The person's own place (installed Nazure); the dev build's folder when it runs portable.
$home2 = Join-Path $env:LOCALAPPDATA "Nazure"
if (-not (Test-Path (Join-Path $home2 "config.json"))) { $home2 = Join-Path $root "src\Nazure\bin\Release\net10.0-windows" }
$config = Get-Content (Join-Path $home2 "config.json") -Raw -Encoding utf8 | ConvertFrom-Json
$dataDir = if ($config.dataDir) { $config.dataDir } else { "data" }
$data = if ([IO.Path]::IsPathRooted($dataDir)) { $dataDir } else { Join-Path $home2 $dataDir }
$current = Join-Path $home2 "letter-model.json"
if (-not (Test-Path $current)) { $current = Join-Path $root "src\Nazure\letter-model.json" }
$work = Join-Path $root "_data"
$stamp = Get-Date -Format "yyyyMMdd-HHmm"
$out = Join-Path $work "model-$stamp.json"

python (Join-Path $PSScriptRoot "personalize.py") $data (Join-Path $work "model-synth7.json") (Join-Path $work "boun\npz") $out `
    --mine-with (Join-Path $work "model-synth7.json") --final $Weight $Threshold --per $PerLetter
if ($LASTEXITCODE -ne 0) { throw "personalize.py failed" }
python (Join-Path $PSScriptRoot "check_model.py") $out (Join-Path $work "boun\npz")
if ($LASTEXITCODE -ne 0) { throw "新しいモデルは見つけられない文字があるので、入れ替えません: $out" }

Copy-Item $current (Join-Path $work "letter-model-before-$stamp.json")
Copy-Item $out (Join-Path $home2 "letter-model.json") -Force
Write-Host "入れ替えました。トレイのメニューで「学習と記録」→「設定を読み直す」を選んでください。前のモデルは _data\letter-model-before-$stamp.json に残してあります。"
