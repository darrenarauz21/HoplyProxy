# Hoply para Android

En el iPhone, Hoply funciona como siempre. En Android, la app hace las dos cosas: **comparte** los datos móviles con una laptop u otro teléfono, y **recibe** internet de otro Android que comparte. En los dos casos el tráfico va por el proxy de Hoply, no por el anclaje de Android, así que el operador lo ve como tráfico del propio teléfono.

```
Laptop ──USB o Wi-Fi──▶ Android (Hoply) ──datos móviles──▶ Internet
Android (Hoply, Recibir) ──zona Wi-Fi──▶ Android (Hoply, Compartir) ──datos móviles──▶ Internet
```

## Instalar

1. Descarga `Hoply.apk` desde [Releases](https://github.com/darrenarauz21/HoplyProxy/releases/latest) en el teléfono.
2. Ábrelo y permite instalar apps de esa fuente cuando Android lo pida.

Requiere Android 10 o posterior.

## Compartir con una laptop

1. En Hoply, pestaña **Compartir**, pulsa **Iniciar**. El proxy sale siempre por los datos móviles, aunque el teléfono tenga Wi-Fi.
2. Conecta el cable y activa **una** de estas dos opciones en el Android:
   - **Anclaje USB** (Ajustes › Redes › Zona Wi-Fi y anclaje). No hace falta nada más en la laptop.
   - **Depuración USB** (Opciones de desarrollador), si la laptop tiene `adb` instalado (Android Studio o las platform-tools). Funciona aunque el operador bloquee el anclaje.
3. En **Hoply Desktop**, elige **USB** y pulsa **Conectar**. Encuentra el teléfono solo, configura el proxy del sistema y lo restaura al desconectar.

Hoply Desktop prueba, en este orden: un iPhone, un Android con depuración USB y un Android con anclaje USB.

**Por Wi-Fi:** une la laptop a la zona Wi-Fi del Android (la de Hoply o la del sistema). En Hoply Desktop elige **Wi-Fi** y deja la IP **vacía**: la busca sola.

## Compartir con otro Android

1. En el teléfono que comparte: **Compartir › Iniciar** y activa **Zona Wi-Fi de Hoply**. Muestra el nombre, la contraseña y un código QR.
   Esta zona no es el anclaje de Android: no la limita el operador ni la bloquea si el plan no incluye anclaje.
2. En el otro Android: únete a esa red (con la cámara y el QR, o a mano). Android puede avisar de que la red no tiene internet; elige mantener la conexión.
3. Abre Hoply en ese Android, pestaña **Recibir**. El teléfono que comparte aparece solo; tócalo y acepta la solicitud de conexión de Android.

No hay que configurar ningún proxy a mano. Hoply crea una VPN local que no transporta tráfico: solo pone el proxy del otro teléfono como proxy del sistema.

## Limitaciones

- **Recibir:** Chrome, WebView y la mayoría de apps usan el proxy del sistema. Las apps que lo ignoran (algunos juegos y apps de videollamada) siguen por la red normal y, sin datos propios, no tendrán internet.
- **Solo TCP.** Como en el iPhone, no pasa UDP: QUIC vuelve a HTTP/2 y las VPN que solo usan UDP no funcionan.
- **Zona Wi-Fi de Hoply:** Android elige el nombre y la contraseña, que cambian cada vez que se enciende. Algunos teléfonos no pueden tenerla a la vez que el punto de acceso del sistema.
- **Batería:** mientras comparte, Hoply mantiene el teléfono y el Wi-Fi despiertos. Detenlo al terminar.

## Para desarrolladores

El proyecto está en `Android/` (Kotlin y Jetpack Compose, `minSdk` 29). El proxy (`app/src/main/java/io/relaynest/hoply/proxy`) es Kotlin puro y habla el mismo protocolo que el del iPhone: SOCKS5, HTTP (`CONNECT` y URL absolutas) y el PAC en `/proxy.pac`, todo en un puerto. Solo atiende a equipos de redes locales.

```sh
gradle -p Android testReleaseUnitTest assembleRelease
```

El workflow **Build Android** lo ejecuta en cada PR que toca `Android/` y publica el artefacto `Hoply-apk`. Para que las versiones se instalen encima de la anterior, define los secretos `HOPLY_KEYSTORE_BASE64`, `HOPLY_KEYSTORE_PASSWORD`, `HOPLY_KEY_ALIAS` y `HOPLY_KEY_PASSWORD`; sin ellos el APK se firma con una clave de depuración distinta en cada compilación.
