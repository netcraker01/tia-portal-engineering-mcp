# Modelo de errores y metadatos de excepciones

Este documento estandariza cómo se lanzan los errores en la capa portal de Siemens, cómo se mapean a respuestas MCP y dónde se adjuntan los metadatos de excepción para garantizar coherencia y observabilidad.

## Principios

- Categorías claras
  - Validación: entrada no válida, recursos ausentes → `PortalErrorCode.InvalidParams` / MCP `InvalidParams`.
  - Estado no válido: la operación no puede continuar por el estado del proyecto o del elemento (p. ej., bloque/tipo inconsistente) → `PortalErrorCode.InvalidState` / MCP `InvalidParams` con orientación.
  - Fallo de operación: problemas de entorno/E/S/API subyacente → `PortalErrorCode.ExportFailed` (o similar) / MCP `InternalError` con un motivo conciso.

- Punto único de decoración
  - No adjunte `Exception.Data` en línea en los puntos de lanzamiento.
  - Cada método portal público (p. ej., `ExportBlock`, `ExportType`) adjunta las claves de contexto estándar en un único bloque catch justo antes de relanzar, lo que garantiza metadatos uniformes en todos los fallos:
    - `softwarePath`
    - `blockPath` / `typePath` (según corresponda)
    - `exportPath` (según corresponda)

- Requisito de coherencia (TIA Portal)
  - TIA Portal no exporta bloques/tipos inconsistentes (`IsConsistent == false`). Las exportaciones de un solo elemento lanzan `InvalidState` con un mensaje claro de compilar primero. Las exportaciones por lotes omiten los elementos inconsistentes y los reportan en una lista dedicada.

## Patrón de la capa portal

Dentro de los métodos de `src/TiaMcpServer/Siemens/Portal.cs`:

- Lance un `PortalException` ligero con un `Code` apropiado desde los puntos que detectan un error (validación, no encontrado, estado no válido).
- Use un único `catch (Exception ex)` por método y canalice hacia el patrón canónico de envolvente (vea `ExportBlock`):

```csharp
catch (Exception ex)
{
    var pex = ex as PortalException ?? new PortalException(PortalErrorCode.ExportFailed, "Export failed", null, ex);

    pex.Data["softwarePath"] = softwarePath;
    pex.Data["blockPath"] = blockPath;
    pex.Data["exportPath"] = exportPath;

    _logger?.LogError(pex, "{MethodName} failed for {SoftwarePath} {BlockPath} -> {ExportPath}", softwarePath, blockPath, exportPath);
    throw pex;
}
```

- Adjunte siempre los metadatos y registre dentro de este único bloque; evite ramificar por tipo de `ex` o duplicar asignaciones de metadatos en otros lugares.
- Mantenga los archivos C# de la capa portal codificados en UTF-8 con BOM (la «firma UTF-8» de Windows) y finales de línea CRLF, para que las herramientas de Siemens conserven los metadatos intactos.

Esto mantiene la decoración y el registro en un solo lugar, evita código repetido y garantiza un contexto coherente incluso en fallos de validación temprana.

## Mapeo MCP

- Mapee `PortalErrorCode.InvalidParams` e `InvalidState` a MCP `InvalidParams` con mensajes de orientación para el usuario.
- Mapee `PortalErrorCode.ExportFailed` (y similares) a MCP `InternalError`, incluya un `Reason` conciso tomado de la excepción interna y registre todos los detalles.
- Para `NotFound`, ofrezca sugerencias cuando la entrada sea ambigua (p. ej., rutas de bloque con un solo nombre).

## Reporte de exportaciones por lotes

- Las respuestas de operaciones por lotes incluyen tanto los elementos exportados como una lista de elementos inconsistentes (omitidos):
  - `ResponseExportBlocks`: `Items` (exportados), `Inconsistent` (omitidos)
  - `ResponseExportTypes`: `Items` (exportados), `Inconsistent` (omitidos)
- `Meta` contiene recuentos de totales, exportados e inconsistentes.

## Formato

- Los archivos C# de la capa portal y sus pruebas unitarias deben conservar finales de línea CRLF de Windows para evitar fallos de análisis de saltos de línea durante los scripts de despliegue.
- La documentación Markdown de este repositorio también debería usar CRLF y UTF-8 con BOM al confirmarse desde Windows, para prevenir los avisos de «firma UTF-8» que detectan las herramientas.