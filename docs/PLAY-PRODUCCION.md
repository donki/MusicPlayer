# Solicitud de acceso a producción en Google Play — Music Player

**Enviada el 2026-11-16 a las 12:08** desde Play Console › Panel (Google dice que suele tardar 7 días o menos y avisa por correo al propietario).
Versión en la prueba cerrada: **2026.11.03.0** (alpha). Verificadores: SwapTest (14/12 al enviar). Pruebas automáticas: 218 de 218 el mismo día.
Vitals en 28 días: un solo ANR (`MessageQueue.nativePollOnce`, Input dispatching timed out, 1 usuario). Sin comentarios en «Comentarios sobre las pruebas».

Respuestas enviadas, en catalán (el idioma de la consola), tal cual:

## Informació sobre la prova tancada

**Com has reclutat usuaris per a la prova tancada?** (277)

```
Amb una app gratuïta d'intercanvi de proves: 12 desenvolupadors provem les apps dels altres durant 14 dies i cada dia pugem una captura com a prova. No he fet servir cap proveïdor de pagament. També l'he provada en un mòbil real amb Android 16 i en un simulador d'Android Auto.
```

**Fins a quin punt t'ha resultat fàcil reclutar verificadors?** — **Difícil** (cal provar cada dia les apps dels companys durant 14 dies).

**Descriu la implicació dels verificadors** (261)

```
Cada dia els verificadors han obert l'app i n'han pujat una captura: la majoria ensenyen la biblioteca, el reproductor o el permís d'accés a la música. Un usuari real l'usaria més estona i també al cotxe amb Android Auto, que pocs verificadors han pogut provar.
```

**Resum dels suggeriments i com els has recollit** (263)

```
Pocs comentaris escrits. Els he recollit revisant cada dia les captures dels verificadors i la consola de Play (Vitals: un sol ANR puntual). Una captura ensenyava notes de veu a Cançons i la pestanya d'artistes buida, i ho reviso. La resta ve de les meves proves.
```

## Informació sobre l'aplicació

**A quin públic objectiu va dirigida?** (212)

```
Persones que tenen la seva música en fitxers al mòbil (MP3, FLAC, OGG...) i la volen escoltar sense subscripcions, també al cotxe amb Android Auto. Sense anuncis, sense compte i sense enviar res si no ho activen.
```

**Com proporciona valor als usuaris?** (248)

```
Reprodueix la música del mòbil agrupada per grup o compositor, amb llistes, preferides, lletra sincronitzada i caràtules, i tota la biblioteca al cotxe amb Android Auto i els controls del volant. La cerca de fotos de grups és opcional i ve apagada.
```

**Instal·lacions esperades el primer any** — **0 - 10.000**.

## Preparació per a la producció

**Quins canvis has fet en funció de la prova tancada?** (272)

```
Android Auto explica què cal fer sense permís o sense música, surten les caràtules al cotxe i ja no es queden en blanc, hi ha preferides, el botó enrere a Android 16, grups sense duplicats i un paquet de 32 bits perquè un verificador amb un mòbil antic no la podia baixar.
```

**Com has decidit que està preparada per a producció?** (241)

```
Les 218 proves automàtiques passen totes, l'he provada en un mòbil real amb Android 16 sense errors, en 14 dies de prova la consola només mostra un ANR puntual d'un usuari i la fitxa, la privadesa i la seguretat de les dades estan completes.
```

## Pendiente

- Revisar lo de la captura de Menechino en SwapTest: notas de voz en Canciones y la pestaña de artistas vacía (lo menciona la respuesta de sugerencias).
