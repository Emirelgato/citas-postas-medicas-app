# Changelog

Todos los cambios relevantes del proyecto **WebConsultasMedicas** se documentan en este archivo siguiendo [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y [Versionado Semántico](https://semver.org/lang/es/).

## [v2.0.0] - Versión final (Semana 8)

### Agregado
- `CHANGELOG.md` con el historial completo de versiones del proyecto.
- Documentación actualizada de ejecución y credenciales de acceso administrativo en `README.md`.

### Validado
- Compilación completa limpia: `dotnet build --no-incremental` con **0 errores y 0 advertencias**.
- Suite de regresión automatizada: **47/47 pruebas aprobadas** (`dotnet test`).

## [v1.2.0] - Pruebas unitarias y calidad de compilación

### Agregado
- `WebConsultasMedicas.Tests/Unit/CitaMedicaServiceTests.cs` con 8 pruebas unitarias sobre `ValidarDisponibilidadAsync`, `RegistrarCitaAsync` y `RegistrarCitaPortalAsync` (casos sin cruce, cruce activo, cita cancelada, otro médico, horario expirado).
- `WebConsultasMedicas.Tests/Integration/CitaMedicaControllerTests.cs` con 2 pruebas aisladas del controlador usando `Moq` sobre `ICitaMedicaService`.

### Corregido
- Eliminación de las 4 advertencias de compilación `CS8602` (posible desreferencia de referencia nula) en `CitaMedicaController` y `PortalController` mediante validaciones defensivas y `ThenInclude(m => m!.Especialidad)`.

## [v1.1.0] - Capa de servicios y disponibilidad unificada

### Cambiado
- **SRP y DIP:** Se extrajo la lógica de negocio, acceso a datos y notificación SignalR de `CitaMedicaController` (de 318 a 147 líneas; acción `Create` POST reducida a 15 líneas) hacia `ICitaMedicaService`, `CitaMedicaService` y `ResultadoOperacion` (`WebConsultasMedicas/Services/`).
- **DRY:** Se unificó la regla de validación de cruces y disponibilidad en `ICitaMedicaService.ValidarDisponibilidadAsync`, reutilizada por el módulo administrativo (`CitaMedicaController`) y el portal del paciente (`PortalController`).
- Registro de `ICitaMedicaService` en el contenedor IoC de `Program.cs`.

## [v1.0.0-avance] - Avance Semana 5

### Corregido
- Registro de dobles de prueba (`IUrlHelperFactory` e `ITempDataDictionaryFactory`) con `Moq` en `AuthControllerLoginTests.cs`, logrando **37/37 pruebas aprobadas**.

### Agregado
- Código base inicial de `WebConsultasMedicas` y suite `WebConsultasMedicas.Tests`.
- Documentación inicial del Entregable 1 y cuadro comparativo.
