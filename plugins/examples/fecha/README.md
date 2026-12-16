# Fecha: un plugin solo con órdenes

El plugin más sencillo de la [guía](../../README.md) (§3): dos acciones que lanzan un script de PowerShell. No tiene servicio ni hay
que compilar nada.

- `plugin.json`: pide `notify` e `input` y declara las acciones «Escribir la fecha» y «Copiar la fecha».
- `fecha.ps1`: escribe la fecha con `mymouse type` o la copia al portapapeles y avisa con `mymouse notify`. Usa el CLI de
  `MYMOUSE_CLI`, así que funciona aunque `mymouse` no esté en el PATH.

## Probarlo

```bash
mymouse plugin link plugins/examples/fecha --watch
mymouse plugin enable fecha
mymouse action run plugin:fecha/copiar
```

O desde GitHub, sin descargar nada: `mymouse plugin install DiegoTorresMijarra/MyMouse/plugins/examples/fecha` (de la última
release; antes de la v8.1, con `@master`). Después, en el editor de MyMouse, ponle la acción «Fecha: Escribir la fecha» a una forma.
