# BotDiscord · creador de servidores de Discord

Invitas el bot a un servidor vacío y lo monta entero solo: roles, categorías, canales, permisos, Comunidad, AutoMod, verificación, tickets, niveles, economía, sorteos y paneles con botones. Después se queda funcionando y lo mantiene.

## Puesta en marcha

Necesitas el [SDK de .NET 10](https://dotnet.microsoft.com/download) o Docker.

1. **Crea el bot.** En <https://discord.com/developers/applications>: *New Application* → *Bot* → *Reset Token*, y copia el token. No hace falta activar nada más: el bot enciende por su cuenta los permisos de gateway que necesita.
2. **Arráncalo.**

   ```bash
   DISCORD_TOKEN=tu_token dotnet run
   ```

   En PowerShell: `$env:DISCORD_TOKEN="tu_token"; dotnet run`

   Con Docker: copia `.env.example` como `.env`, pon el token y ejecuta `docker compose up -d --build`.
3. **Crea un servidor vacío** en Discord (botón **+** → *Crear el mío*).
4. **Abre el enlace** que el bot muestra al arrancar y elige ese servidor.

Tarda unos minutos, según lo rápido que Discord acepte las peticiones; la consola muestra cada paso. Al acabar, en el canal del equipo encontrarás el informe, la invitación permanente y el panel de bots externos.

> El token da control total sobre el bot. No lo subas a GitHub: `.env` y `Config/config.json` ya están en `.gitignore`.

### Lo que Discord no deja automatizar

| Paso | Por qué |
| --- | --- |
| Crear la aplicación y el token | Exige iniciar sesión en el portal |
| Crear el servidor vacío | Discord retiró en 2025 la creación de servidores por parte de bots |
| Autorizar cada bot externo | Solo una persona con permisos puede añadir un bot |
| Configurar los paneles web de esos bots | Cada uno tiene el suyo y no ofrece API para ello |

Por eso las funciones de los bots más usados vienen **integradas**: el servidor funciona completo sin añadir ningún otro.

## Plantillas

| Id | Para qué |
| --- | --- |
| `barrio` | Comunidad con humor marroquí-español: regiones, zoco, tetería y mezquita (por defecto) |
| `gaming` | Clanes y grupos de juego: búsqueda de equipo, torneos y salas de voz |
| `comunidad` | Seguidores, amigos o creadores de contenido |
| `estudio` | Dudas por materia, apuntes y salas de concentración |
| `negocio` | Atención al cliente y comunidad de una marca o proyecto |

Se elige con `BOT_TEMPLATE=gaming`, o desde Discord con `/servidor crear`.

## Qué incluye y a qué bot sustituye

| Módulo | En lugar de | Qué hace |
| --- | --- | --- |
| Verificación | Captcha.bot, Wick | Botón, suma y antigüedad mínima de la cuenta |
| Autoroles | Carl-bot, YAGPDB | Un menú por grupo |
| Niveles | MEE6, Arcane | Experiencia por texto y voz, con roles de recompensa |
| Economía | UnbelievaBoat | Trabajo, racha diaria, casino y tienda de roles |
| Tickets | Ticket Tool | Canal privado y transcripción al cerrar |
| Salas de voz | TempVoice | Sala propia al entrar en un canal; se borra al vaciarse |
| Moderación | Dyno | Bans, silencios, limpieza y avisos con sanción automática |
| AutoMod y antirraid | Wick | Reglas nativas de Discord y pausa de invitaciones ante oleadas |
| Registro | Logger | Mensajes borrados y editados, roles, entradas y salidas |
| Sorteos, cumpleaños, sugerencias, confesiones | GiveawayBot, Birthday Bot… | Se resuelven y publican solos |
| Juegos gratis | FreeStuff | Avisa de los regalos de Epic Games |
| Horarios de rezo y versículo diario | — | Solo en `barrio` |

### Bots externos

Para lo que no tiene sentido replicar (música, gráficas, memes) hay un panel en el canal del equipo con un botón por bot. Pulsas y autorizas. En cuanto el bot entra, este le da su rol, lo coloca por debajo del staff, le abre solo los canales que necesita y publica qué falta por hacer en su panel.

Antes de enseñar cada enlace se comprueba en Discord que el ID es de un bot verificado con el nombre esperado. A ninguno se le pide Administrador. El catálogo está en `Data/bots.json`.

## Comandos

| Quién | Comandos |
| --- | --- |
| Administradores | `/servidor crear` · `reparar` · `estado` · `clonar` · `exportar` |
| Equipo | `/aviso` · `/silenciar` · `/quitar-silencio` · `/expulsar` · `/ban` · `/limpiar` · `/cerrar-canal` · `/abrir-canal` · `/sorteo` · `/encuesta` |
| Todos | `/ayuda` · `/nivel` · `/ranking` · `/saldo` · `/diario` · `/trabajar` · `/crimen` · `/pagar` · `/tienda` · `/ruleta` · `/tragaperras` · `/ricos` · `/sala` · `/confesar` · `/cumple` |

- **`/servidor reparar`** recrea lo que falte y devuelve permisos, temas y roles a lo que dice la plantilla.
- **`/servidor clonar`** genera un enlace oficial de Discord que crea una copia del servidor con un clic.
- **`/servidor exportar`** descarga la estructura de cualquier servidor como plantilla.

Desde la consola:

```bash
dotnet run -- crear     # monta el servidor de DISCORD_GUILD_ID y termina
dotnet run -- reparar   # lo restaura y termina
dotnet run -- menu      # menú interactivo
dotnet run -- validar   # comprueba las plantillas sin conectarse
dotnet run -- invitar   # muestra el enlace de invitación
```

## ¿Qué pasa con un servidor que ya tiene contenido?

Un servidor cuenta como nuevo si tiene como mucho 3 canales y 10 miembros. En los demás, el bot no toca nada al entrar: solo saluda y espera a que un administrador use `/servidor crear`, que **añade** lo que falta y reutiliza lo que tenga el mismo nombre. Nunca borra canales ni roles tuyos, pero sí sustituye algunos ajustes: permisos de @everyone, nivel de verificación, filtro de contenido, notificaciones, idioma, y canales de normas, sistema y ausentes. También recoloca tus roles entre los de miembro y los del equipo (los que tengan Administrador, por encima). El comando te lo enseña antes de empezar. Los únicos que elimina son los que crea Discord por defecto («general»), y solo si el servidor es nuevo y nadie ha escrito en ellos.

El montaje se puede repetir o interrumpir sin duplicar nada.

## Configuración

Las variables de entorno tienen prioridad sobre `Config/config.json` (copia `Config/config.example.json`).

| Variable | Por defecto | Qué hace |
| --- | --- | --- |
| `DISCORD_TOKEN` | — | Token del bot. Obligatorio |
| `BOT_TEMPLATE` | `barrio` | Plantilla de los servidores nuevos |
| `DISCORD_GUILD_ID` | — | Servidor que se monta al arrancar aunque ya tenga contenido |
| `BOT_AUTO_SETUP` | `true` | `false` para montar solo con `/servidor crear` |
| `BOT_DB_PATH` | `bot-data/bot.db` | Niveles, dinero, avisos y tickets. Haz copia de este archivo |

### Crear tu propia plantilla

Copia una carpeta de `Templates/` y edita sus tres archivos:

- `roles.json`: roles, colores y permisos.
- `channels.json`: categorías, canales y quién ve cada uno.
- `template.json`: ajustes, textos, módulos y bots. Un módulo que no aparece queda desactivado.

`dotnet run -- validar` avisa de nombres mal escritos, límites de Discord y roles de moderación que alguien pudiera conseguir por su cuenta.

## Seguridad

- El bot pide **Administrador**. Discord lo exige para activar Comunidad, y sin él no vería los canales privados y los duplicaría.
- Los canales nacen ya con sus permisos: nunca están abiertos ni un instante.
- Las confesiones no guardan quién las escribe, ni en la base de datos ni en el registro.
- En `barrio`, los roles de identidad los elige cada uno, así que la sala de voz reservada a `🚺 Sultana` es tan privada como esa elección. Si necesitas garantías, haz que ese rol lo dé el equipo.

## Desarrollo

```bash
dotnet test
```

Las pruebas arrancan el bot real contra un Discord simulado en memoria (REST y gateway) que aplica sus límites y su jerarquía de roles. Montan las cinco plantillas y usan cada módulo como lo haría un miembro.

| Carpeta | Contenido |
| --- | --- |
| `Services/` | Constructor del servidor, plantillas y validador |
| `Features/` | Módulos automáticos |
| `Modules/` | Comandos y botones |
| `Storage/` | Base de datos SQLite |
| `Core/` | Reglas sin dependencias de Discord |
