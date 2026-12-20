# Adapts the letter model to the recorded hand again, including what everyday use has picked up,
# and puts it into the built app. Then choose 「設定を読み直す」 in the tray menu (or restart the app).
#
#   powershell -File tools\retrain.ps1 [-Weight 0.35] [-Threshold 0.97]
param(
    [double]$Weight = 0.35,
    [double]$Threshold = 0.97,
    # 文字ごとの基準（普段の動きでの誤作動と、手書きの当たりやすさを見て決めた。12/21）
    [string]$PerLetter = "letterC=0.9,letterV=0.97,letterX=0.9,letterD=0.95,chevronLeft=0.97,chevronRight=0.9"
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$app = Join-Path $root "src\Gushagusha\bin\Release\net10.0-windows"
$config = Get-Content (Join-Path $app "config.json") -Raw -Encoding utf8 | ConvertFrom-Json
$data = if ([IO.Path]::IsPathRooted($config.dataDir)) { $config.dataDir } else { Join-Path $app $config.dataDir }
$work = Join-Path $root "_data"
$stamp = Get-Date -Format "yyyyMMdd-HHmm"
$out = Join-Path $work "model-$stamp.json"

python (Join-Path $PSScriptRoot "personalize.py") $data (Join-Path $work "model-v4.json") (Join-Path $work "boun\npz") $out `
    --mine-with (Join-Path $app "letter-model.json") --final $Weight $Threshold --per $PerLetter
if ($LASTEXITCODE -ne 0) { throw "personalize.py failed" }

Copy-Item (Join-Path $app "letter-model.json") (Join-Path $work "letter-model-before-$stamp.json")
Copy-Item $out (Join-Path $app "letter-model.json") -Force
Copy-Item $out (Join-Path $root "src\Gushagusha\letter-model.json") -Force
Write-Host "入れ替えました。トレイのメニューで「設定を読み直す」を選んでください。前のモデルは _data\letter-model-before-$stamp.json に残してあります。"
