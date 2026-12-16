# Pomodoro: un plugin con un servicio en Node.js

El ejemplo de la [guía](../../README.md) (§4) para un servicio en otro lenguaje que no sea C#. Necesita
[Node.js](https://nodejs.org) 22 o más nueva en el PC, y nada más: usa el WebSocket que trae Node, sin paquetes de npm.

- `plugin.json`: pide `notify` y `toolbox`, arranca `node service.js` como servicio y declara la acción «Empezar o parar».
- `service.js`: se conecta a MyMouse, pone una tarjeta «Pomodoro de 25 min» con el botón «Empezar» en la caja de herramientas,
  la actualiza cada minuto y avisa al terminar. La acción y el botón empiezan o paran el pomodoro.
- Los minutos se cambian con `{ "minutes": 50 }` en `config.json`, en su carpeta de configuración
  (`%APPDATA%\MyMouse\plugin-config\pomodoro`).

## Probarlo

```bash
mymouse plugin link plugins/examples/pomodoro --watch
mymouse plugin enable pomodoro
mymouse action run plugin:pomodoro/empezar
```

O desde GitHub: `mymouse plugin install DiegoTorresMijarra/MyMouse/plugins/examples/pomodoro` (de la última release; antes de la
v8.1, con `@master`).

Un test (`GuideExampleTests`) lo arranca de verdad: MyMouse lanza `node service.js`, el servicio se conecta, pone su
tarjeta, recibe la acción y avisa.
