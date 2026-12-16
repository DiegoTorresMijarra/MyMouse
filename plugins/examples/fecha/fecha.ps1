# «Fecha», el plugin de ejemplo más sencillo de MyMouse (plugins/README.md §3): solo órdenes, sin servicio y sin compilar nada.
# MyMouse lanza este script cuando usas una de sus acciones, con la carpeta del plugin como carpeta de trabajo y, en el entorno,
# MYMOUSE_CLI (la ruta del CLI mymouse.exe) y MYMOUSE_TOKEN (el token del plugin: la primera llamada al CLI cuenta como el plugin
# y solo puede hacer lo que pide su plugin.json, aquí notify e input).
param([string] $Que = "escribir")

$fecha = Get-Date -Format "dd/MM/yyyy"
$mymouse = if ($env:MYMOUSE_CLI) { $env:MYMOUSE_CLI } else { "mymouse" }

if ($Que -eq "copiar") {
    Set-Clipboard -Value $fecha
    & $mymouse notify --title "Fecha" "Copiada: $fecha"
} else {
    & $mymouse type $fecha # input.text: necesita el permiso input
}
exit $LASTEXITCODE
