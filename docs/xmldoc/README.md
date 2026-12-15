# IntelliSense en inglés

Los comentarios `///` del código están en español (regla del proyecto). Al empaquetar
(`Directory.Build.targets`), cada librería pública lleva dos XML de documentación por TFM:

| En el paquete | De dónde sale |
|---|---|
| `lib/<tfm>/es/<Ensamblado>.xml` | El que genera el compilador (español) |
| `lib/<tfm>/<Ensamblado>.xml` (neutro) | `docs/xmldoc/en/<Ensamblado>.xml`, la traducción inglesa |

Visual Studio y Rider eligen el de la cultura del IDE y, si no hay, el neutro.

El inglés solo cubre la API pública (lo que lista `api/<Ensamblado>.txt`), con los mismos ids y
las mismas partes (`summary`, `param`, `returns`…) que el español. Al añadir o cambiar un `///`
público, se añade o corrige aquí su entrada. `XmlDocTests` (Host.Tests) falla si falta una
entrada, sobra una, sus partes no coinciden o queda texto en español, y lista lo que falta con su
texto español para traducirlo.
