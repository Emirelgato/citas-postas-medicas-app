using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using WebConsultasMedicas.Data;
using WebConsultasMedicas.Models;
using WebConsultasMedicas.Services;

namespace WebConsultasMedicas.Controllers;

[Authorize(Roles = "Paciente,Administrador")]
public class PortalController : Controller
{
    private readonly ApplicationDbContext _context;
    private readonly ICitaMedicaService _citaService;

    public PortalController(ApplicationDbContext context, ICitaMedicaService citaService)
    {
        _context = context;
        _citaService = citaService;
    }

    // Método paja para buscar a los doctores por especialidad o por su nombre.
    public async Task<IActionResult> Buscar(int? idEspecialidad, string? medico)
    {
        ViewData["Title"] = "Agendar cita";

        var especialidades = await _context.Especialidades.AsNoTracking()
            .Where(e => e.Estado)
            .OrderBy(e => e.Nombre)
            .ToListAsync();

        var medicoQuery = medico?.Trim();
        var medicosQuery = _context.Medicos.AsNoTracking()
            .Include(m => m.Especialidad)
            .Where(m => m.Estado && m.Especialidad.Estado);

        if (idEspecialidad.HasValue)
        {
            medicosQuery = medicosQuery.Where(m => m.IdEspecialidad == idEspecialidad.Value);
        }

        if (!string.IsNullOrWhiteSpace(medicoQuery))
        {
            medicosQuery = medicosQuery.Where(m =>
                (m.Nombres + " " + m.ApellidoPaterno + " " + m.ApellidoMaterno).Contains(medicoQuery));
        }

        var medicos = await medicosQuery
            .OrderBy(m => m.Especialidad.Nombre)
            .ThenBy(m => m.ApellidoPaterno)
            .ThenBy(m => m.Nombres)
            .ToListAsync();

        return View(new PortalBuscarMedicosViewModel
        {
            IdEspecialidad = idEspecialidad,
            MedicoQuery = medicoQuery,
            Medicos = medicos,
            Especialidades = new SelectList(especialidades, nameof(Especialidad.IdEspecialidad), nameof(Especialidad.Nombre), idEspecialidad)
        });
    }

    // Aquí jalamos los horarios disponibles del doc, filtrando los que ya pasaron o ya están ocupados.
    public async Task<IActionResult> Horarios(int idMedico)
    {
        ViewData["Title"] = "Horarios";

        var medico = await _context.Medicos.AsNoTracking()
            .Include(m => m.Especialidad)
            .FirstOrDefaultAsync(m => m.IdMedico == idMedico && m.Estado);

        if (medico is null)
        {
            return NotFound();
        }

        var horarios = await _citaService.ObtenerHorariosDisponiblesPortalAsync(idMedico);

        ViewBag.Medico = medico;
        return View(horarios);
    }

    // Acá cargamos el formulario para que el paciente (o el admin) separe su cita.
    public async Task<IActionResult> Reservar(int idHorarioMedico)
    {
        ViewData["Title"] = "Reservar cita";

        var horario = await _context.HorariosMedicos.AsNoTracking()
            .Include(h => h.Medico)
            .ThenInclude(m => m.Especialidad)
            .Include(h => h.Turno)
            .FirstOrDefaultAsync(h => h.IdHorarioMedico == idHorarioMedico);

        if (horario is null)
        {
            return NotFound();
        }

        var model = new PortalReservarViewModel
        {
            IdHorarioMedico = idHorarioMedico,
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio,
            Horario = horario
        };

        if (User.IsInRole("Administrador"))
        {
            var pacientes = await _context.Pacientes.AsNoTracking()
                .Include(p => p.Usuario)
                .Where(p => p.Estado && p.Usuario.Estado)
                .OrderBy(p => p.ApellidoPaterno)
                .ThenBy(p => p.ApellidoMaterno)
                .ThenBy(p => p.Nombres)
                .Select(p => new
                {
                    p.IdPaciente,
                    Nombre = $"{p.ApellidoPaterno} {p.ApellidoMaterno}, {p.Nombres} ({p.DNI})"
                })
                .ToListAsync();

            model.Pacientes = new SelectList(pacientes, "IdPaciente", "Nombre");
        }

        model.HorasDisponibles = BuildHorasSelectList(horario, model.HoraCita);
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    // Acá procesamos la reserva y la guardamos en la base de datos si todo cuadra.
    public async Task<IActionResult> Reservar(PortalReservarViewModel model)
    {
        ViewData["Title"] = "Reservar cita";

        var horario = await _context.HorariosMedicos.AsNoTracking()
            .Include(h => h.Medico)
            .ThenInclude(m => m.Especialidad)
            .Include(h => h.Turno)
            .FirstOrDefaultAsync(h => h.IdHorarioMedico == model.IdHorarioMedico);

        if (horario is null)
        {
            return NotFound();
        }

        model.Horario = horario;
        model.HorasDisponibles = BuildHorasSelectList(horario, model.HoraCita);

        int pacienteId;
        if (User.IsInRole("Administrador"))
        {
            if (model.IdPaciente is null || model.IdPaciente.Value <= 0)
            {
                ModelState.AddModelError(nameof(PortalReservarViewModel.IdPaciente), "Seleccione un paciente.");
            }
            else
            {
                var existsPaciente = await _context.Pacientes.AsNoTracking()
                    .Include(p => p.Usuario)
                    .AnyAsync(p => p.IdPaciente == model.IdPaciente.Value && p.Estado && p.Usuario.Estado);

                if (!existsPaciente)
                {
                    ModelState.AddModelError(nameof(PortalReservarViewModel.IdPaciente), "Paciente inválido.");
                }
            }

            var pacientes = await _context.Pacientes.AsNoTracking()
                .Include(p => p.Usuario)
                .Where(p => p.Estado && p.Usuario.Estado)
                .OrderBy(p => p.ApellidoPaterno)
                .ThenBy(p => p.ApellidoMaterno)
                .ThenBy(p => p.Nombres)
                .Select(p => new
                {
                    p.IdPaciente,
                    Nombre = $"{p.ApellidoPaterno} {p.ApellidoMaterno}, {p.Nombres} ({p.DNI})"
                })
                .ToListAsync();
            model.Pacientes = new SelectList(pacientes, "IdPaciente", "Nombre", model.IdPaciente);

            pacienteId = model.IdPaciente ?? 0;
        }
        else
        {
            var idUsuario = GetUsuarioId();
            if (idUsuario is null)
            {
                return Forbid();
            }

            pacienteId = await _context.Pacientes
                .Where(p => p.IdUsuario == idUsuario.Value)
                .Select(p => p.IdPaciente)
                .FirstOrDefaultAsync();

            if (pacienteId == 0)
            {
                TempData["Error"] = "No se encontró tu perfil de paciente.";
                return RedirectToAction(nameof(Buscar));
            }
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var resultado = await _citaService.RegistrarCitaPortalAsync(model, pacienteId);
        if (!resultado.EsExitoso)
        {
            if (!string.IsNullOrWhiteSpace(resultado.CampoError))
                ModelState.AddModelError(resultado.CampoError, resultado.MensajeError!);
            else
                ModelState.AddModelError(string.Empty, resultado.MensajeError ?? "No se pudo registrar la cita.");

            return View(model);
        }

        TempData["Success"] = resultado.MensajeExito ?? "Cita registrada.";
        return RedirectToAction(nameof(MisCitas));
    }

    public async Task<IActionResult> MisCitas()
    {
        ViewData["Title"] = "Mis citas";

        var idUsuario = GetUsuarioId();
        if (idUsuario is null) return Forbid();

        var pacienteId = await _context.Pacientes
            .Where(p => p.IdUsuario == idUsuario.Value)
            .Select(p => p.IdPaciente)
            .FirstOrDefaultAsync();

        if (pacienteId == 0)
        {
            TempData["Error"] = "No se encontró tu perfil de paciente.";
            return RedirectToAction(nameof(Buscar));
        }

        var items = await _context.CitasMedicas.AsNoTracking()
            .Include(c => c.Medico)
            .Include(c => c.Especialidad)
            .Include(c => c.EstadoCita)
            .Where(c => c.IdPaciente == pacienteId)
            .OrderByDescending(c => c.FechaCita)
            .ThenByDescending(c => c.HoraCita)
            .Take(200)
            .ToListAsync();

        return View(items);
    }

    public async Task<IActionResult> Detalle(int idCita)
    {
        ViewData["Title"] = "Detalle de cita";

        var idUsuario = GetUsuarioId();
        if (idUsuario is null) return Forbid();

        var pacienteId = await _context.Pacientes
            .Where(p => p.IdUsuario == idUsuario.Value)
            .Select(p => p.IdPaciente)
            .FirstOrDefaultAsync();

        if (pacienteId == 0)
        {
            TempData["Error"] = "No se encontró tu perfil de paciente.";
            return RedirectToAction(nameof(MisCitas));
        }

        var cita = await _context.CitasMedicas.AsNoTracking()
            .Include(c => c.Medico)
            .Include(c => c.Especialidad)
            .Include(c => c.EstadoCita)
            .FirstOrDefaultAsync(c => c.IdCita == idCita && c.IdPaciente == pacienteId);

        if (cita is null) return NotFound();

        var historial = await _context.HistorialCitas.AsNoTracking()
            .Include(h => h.EstadoCita)
            .Where(h => h.IdCita == cita.IdCita)
            .OrderByDescending(h => h.FechaCambio)
            .ToListAsync();

        ViewBag.Cita = cita;
        return View(historial);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancelar(int idCita)
    {
        var idUsuario = GetUsuarioId();
        if (idUsuario is null) return Forbid();

        var pacienteId = await _context.Pacientes
            .Where(p => p.IdUsuario == idUsuario.Value)
            .Select(p => p.IdPaciente)
            .FirstOrDefaultAsync();

        if (pacienteId == 0) return Forbid();

        var resultado = await _citaService.CancelarCitaPacienteAsync(idCita, pacienteId, User.Identity?.Name);
        if (resultado.MensajeError == "NOT_FOUND")
            return NotFound();

        if (resultado.EsExitoso)
            TempData["Success"] = resultado.MensajeExito ?? "Cita cancelada.";
        else
            TempData["Error"] = resultado.MensajeError;

        return RedirectToAction(nameof(MisCitas));
    }

    private int? GetUsuarioId()
    {
        var claim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (int.TryParse(claim, out var id))
        {
            return id;
        }
        return null;
    }

    private static SelectList BuildHorasSelectList(HorarioMedico horario, TimeOnly selected)
    {
        var value = horario.HoraInicio.ToString("hh:mm tt");
        return new SelectList(new[] { value }, value);
    }
}

