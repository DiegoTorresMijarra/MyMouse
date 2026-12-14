<#
.SYNOPSIS
  Graba a la vez el móvil y la pantalla de Windows y los monta lado a lado (docs/spec-v7-guia.md §3.2).

.DESCRIPTION
  Es para uso real, no simulado: la persona hace los gestos en el móvil y el script solo graba.
  - El móvil se graba con `adb exec-out screenrecord` (hay que tenerlo conectado por USB con la depuración activada).
  - La pantalla de Windows se graba con ffmpeg (`gdigrab`).
  - Se montan con ffmpeg (`hstack`, con el móvil a escala) en out\demo-<fecha>.mp4.
  ffmpeg y adb no van en el repositorio. Si faltan, el script dice cómo instalarlos.

.PARAMETER Seconds
  Duración de la grabación (de 1 a 180: es el máximo de screenrecord). Por defecto, 30.

.PARAMETER Fps
  Fotogramas por segundo de la pantalla del PC. Por defecto, 30.

.EXAMPLE
  powershell -File tools\demo\record.ps1 -Seconds 20
#>
param(
    [ValidateRange(1, 180)][int]$Seconds = 30,
    [int]$Fps = 30
)

$ErrorActionPreference = 'Stop'

function Require-Tool([string]$name, [string]$help) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) {
        Write-Error "Falta '$name'. $help"
    }
}

Require-Tool 'ffmpeg' "Instálalo con: winget install Gyan.FFmpeg  (y abre una terminal nueva)."
Require-Tool 'adb' "Instálalo con: winget install Google.PlatformTools  (y abre una terminal nueva)."

$devices = (& adb devices) | Select-String -Pattern "`tdevice$"
if (-not $devices) {
    Write-Error "No hay ningún móvil conectado. Conéctalo por USB y acepta la depuración USB."
}

$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$outDir = Join-Path $root 'out'
New-Item -ItemType Directory -Force $outDir | Out-Null
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$tmp = Join-Path $env:TEMP "mymouse-demo-$stamp"
New-Item -ItemType Directory -Force $tmp | Out-Null
$phone = Join-Path $tmp 'phone.mp4'
$pc = Join-Path $tmp 'pc.mp4'
$final = Join-Path $outDir "demo-$stamp.mp4"

Write-Host "Grabando $Seconds s: haz los gestos en el móvil. Empieza en 3 segundos..."
Start-Sleep -Seconds 3

# El móvil: screenrecord vuelca el vídeo por la salida; cmd /c evita que PowerShell estropee los bytes al redirigir.
$phoneJob = Start-Process -PassThru -WindowStyle Hidden -FilePath 'cmd.exe' `
    -ArgumentList "/c adb exec-out screenrecord --output-format=h264 --time-limit $Seconds - > `"$tmp\phone.h264`""
# La pantalla del PC.
$pcJob = Start-Process -PassThru -WindowStyle Hidden -FilePath 'ffmpeg' `
    -ArgumentList "-y -f gdigrab -framerate $Fps -i desktop -t $Seconds -c:v libx264 -preset ultrafast -pix_fmt yuv420p `"$pc`""

$phoneJob.WaitForExit()
$pcJob.WaitForExit()

# El h264 en bruto del móvil, a mp4 a $Fps fotogramas.
& ffmpeg -y -loglevel error -framerate $Fps -i "$tmp\phone.h264" -c:v libx264 -pix_fmt yuv420p $phone
if (-not (Test-Path $phone) -or -not (Test-Path $pc)) { Write-Error "La grabación no se completó." }

# Lado a lado: el móvil a la altura de la pantalla del PC (dimensiones pares para el códec).
& ffmpeg -y -loglevel error -i $pc -i $phone `
    -filter_complex "[1:v][0:v]scale2ref=w=oh*mdar:h=ih[phone][pc];[pc][phone]hstack=inputs=2,scale=trunc(iw/2)*2:trunc(ih/2)*2[v]" `
    -map '[v]' -c:v libx264 -pix_fmt yuv420p $final

Remove-Item -Recurse -Force $tmp
Write-Host "Listo: $final"
