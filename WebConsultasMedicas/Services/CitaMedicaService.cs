using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WebConsultasMedicas.Data;
using WebConsultasMedicas.Hubs;
using WebConsultasMedicas.Models;
using WebConsultasMedicas.Models.Citas;

namespace WebConsultasMedicas.Services;

public class CitaMedicaService : ICitaMedicaService
{
    private const int EstadoProgramada = 1;
    private const int EstadoCancelada = 3;
    private const int EstadoNoAsistio = 5;

    private readonly ApplicationDbContext _context;
    private readonly IHubContext<CitasHub> _hub;

    public CitaMedicaService(ApplicationDbContext context, IHubContext<CitasHub> hub)
    {
        _context = context;
        _hub = hub;
    }

    public async Task<List<CitaMedica>> ListarCitasRecientesAsync(int limite = 200)
    {
        return await _context.CitasMedicas
            .Include(c => c.Paciente)
            .Include(c => c.Medico)
            .Include(c => c.Especialidad)
            .Include(c => c.EstadoCita)
            .AsNoTracking()
            .OrderByDescending(c => c.FechaCita)
            .ThenByDescending(c => c.HoraCita)
            .Take(limite)
            .ToListAsync();
    }

    public async Task<CitaMedica?> ObtenerParaEdicionAsync(int id)
    {
        return await _context.CitasMedicas.FindAsync(id);
    }

    public async Task<CitaMedica?> ObtenerDetalleAsync(int id)
    {
        return await _context.CitasMedicas
            .Include(c => c.Paciente)
            .Include(c => c.Medico)
            .Include(c => c.Especialidad)
            .Include(c => c.EstadoCita)
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.IdCita == id);
    }

    public async Task<bool> ValidarDisponibilidadAsync(
        int idMedico,
        DateOnly fechaCita,
        TimeOnly horaCita,
        int? idHorarioMedico = null,
        int? excluirIdCita = null)
    {
        var query = _context.CitasMedicas.AsNoTracking()
            .Where(c => c.IdEstadoCita != EstadoCancelada && c.IdEstadoCita != EstadoNoAsistio);

        if (excluirIdCita.HasValue)
        {
            query = query.Where(c => c.IdCita != excluirIdCita.Value);
        }

        var existeConflicto = await query.AnyAsync(c =>
            (c.IdMedico == idMedico && c.FechaCita == fechaCita && c.HoraCita == horaCita) ||
            (idHorarioMedico.HasValue && c.IdHorarioMedico == idHorarioMedico.Value && c.FechaCita == fechaCita));

        return !existeConflicto;
    }

    public async Task<List<HorarioMedico>> ObtenerHorariosDisponiblesPortalAsync(int idMedico)
    {
        var reservedHorarioIds = _context.CitasMedicas.AsNoTracking()
            .Where(c => c.IdEstadoCita != EstadoCancelada && c.IdEstadoCita != EstadoNoAsistio)
            .Select(c => c.IdHorarioMedico)
            .Distinct();

        var hoy = DateOnly.FromDateTime(DateTime.Today);
        var ahora = TimeOnly.FromDateTime(DateTime.Now);

        return await _context.HorariosMedicos.AsNoTracking()
            .Include(h => h.Turno)
            .Where(h => h.IdMedico == idMedico && h.Estado)
            .Where(h => h.Fecha > hoy || (h.Fecha == hoy && h.HoraInicio > ahora))
            .Where(h => !reservedHorarioIds.Contains(h.IdHorarioMedico))
            .OrderBy(h => h.Fecha)
            .ThenBy(h => h.HoraInicio)
            .ToListAsync();
    }

    public async Task<ResultadoOperacion> RegistrarCitaAsync(CitaNuevaViewModel model)
    {
        var horario = await _context.HorariosMedicos.AsNoTracking()
            .FirstOrDefaultAsync(h =>
                h.IdHorarioMedico == model.IdHorarioMedico &&
                h.Estado &&
                h.Fecha == model.FechaCita &&
                h.IdMedico == model.IdMedico &&
                h.IdEspecialidad == model.IdEspecialidad);

        if (horario is null)
        {
            return ResultadoOperacion.Error(
                "Horario inválido para la fecha/médico seleccionados.",
                nameof(CitaNuevaViewModel.IdHorarioMedico));
        }

        var disponible = await ValidarDisponibilidadAsync(
            horario.IdMedico,
            horario.Fecha,
            horario.HoraInicio,
            horario.IdHorarioMedico);

        if (!disponible)
        {
            return ResultadoOperacion.Error(
                "El médico ya cuenta con una cita activa en esa fecha y hora.",
                nameof(CitaNuevaViewModel.IdHorarioMedico));
        }

        var pacienteId = model.IdPaciente.GetValueOrDefault();
        var crucePaciente = await _context.CitasMedicas.AsNoTracking()
            .AnyAsync(c =>
                c.IdPaciente == pacienteId &&
                c.FechaCita == horario.Fecha &&
                c.HoraCita == horario.HoraInicio &&
                c.IdEstadoCita != EstadoCancelada &&
                c.IdEstadoCita != EstadoNoAsistio);

        if (crucePaciente)
        {
            return ResultadoOperacion.Error(
                "El paciente ya tiene una cita registrada en esa fecha y hora.",
                nameof(CitaNuevaViewModel.IdPaciente));
        }

        var item = new CitaMedica
        {
            IdPaciente = pacienteId,
            IdHorarioMedico = horario.IdHorarioMedico,
            IdMedico = horario.IdMedico,
            IdEspecialidad = horario.IdEspecialidad,
            IdEstadoCita = EstadoProgramada,
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio,
            MotivoConsulta = null,
            Observacion = null
        };

        _context.CitasMedicas.Add(item);
        try
        {
            await _context.SaveChangesAsync();
            await NotificarActualizacionMedicoAsync(item.IdMedico);
            return ResultadoOperacion.Ok("Cita registrada (Programada).", item.IdCita);
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Error("No se pudo guardar. Verifica duplicados/horarios.");
        }
    }

    public async Task<ResultadoOperacion> RegistrarCitaPortalAsync(PortalReservarViewModel model, int idPaciente)
    {
        var horario = await _context.HorariosMedicos.AsNoTracking()
            .FirstOrDefaultAsync(h => h.IdHorarioMedico == model.IdHorarioMedico && h.Estado);

        if (horario is null)
        {
            return ResultadoOperacion.Error("El horario seleccionado no existe o no está activo.");
        }

        if (model.FechaCita != horario.Fecha)
        {
            return ResultadoOperacion.Error(
                "La fecha no coincide con la fecha del horario.",
                nameof(PortalReservarViewModel.FechaCita));
        }

        if (model.HoraCita != horario.HoraInicio)
        {
            return ResultadoOperacion.Error(
                "La hora no coincide con el inicio del bloque.",
                nameof(PortalReservarViewModel.HoraCita));
        }

        var hoy = DateOnly.FromDateTime(DateTime.Today);
        var ahora = TimeOnly.FromDateTime(DateTime.Now);
        if (horario.Fecha < hoy || (horario.Fecha == hoy && horario.HoraInicio <= ahora))
        {
            return ResultadoOperacion.Error(
                "El horario seleccionado ya ha expirado. Por favor, vuelva a buscar horarios disponibles.");
        }

        var disponible = await ValidarDisponibilidadAsync(
            horario.IdMedico,
            model.FechaCita,
            model.HoraCita,
            horario.IdHorarioMedico);

        if (!disponible)
        {
            return ResultadoOperacion.Error("Ese bloque ya está reservado para esa fecha.");
        }

        var crucePaciente = await _context.CitasMedicas.AsNoTracking()
            .AnyAsync(c =>
                c.IdPaciente == idPaciente &&
                c.FechaCita == model.FechaCita &&
                c.HoraCita == model.HoraCita &&
                c.IdEstadoCita != EstadoCancelada &&
                c.IdEstadoCita != EstadoNoAsistio);

        if (crucePaciente)
        {
            return ResultadoOperacion.Error("Ya cuentas con una cita reservada en ese mismo horario.");
        }

        var cita = new CitaMedica
        {
            IdPaciente = idPaciente,
            IdHorarioMedico = horario.IdHorarioMedico,
            IdMedico = horario.IdMedico,
            IdEspecialidad = horario.IdEspecialidad,
            IdEstadoCita = EstadoProgramada,
            FechaCita = model.FechaCita,
            HoraCita = model.HoraCita,
            MotivoConsulta = model.MotivoConsulta,
            Observacion = model.Observacion
        };

        _context.CitasMedicas.Add(cita);
        try
        {
            await _context.SaveChangesAsync();
            await NotificarActualizacionMedicoAsync(cita.IdMedico);
            return ResultadoOperacion.Ok("Cita registrada.", cita.IdCita);
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Error("No se pudo registrar. Puede existir un conflicto de horario.");
        }
    }

    public async Task<ResultadoOperacion> ActualizarCitaAsync(CitaMedica item)
    {
        var horarioInfo = await _context.HorariosMedicos.AsNoTracking()
            .Where(h => h.IdHorarioMedico == item.IdHorarioMedico)
            .Select(h => new { h.IdMedico, h.IdEspecialidad, h.Fecha, h.HoraInicio })
            .FirstOrDefaultAsync();

        if (horarioInfo is null)
        {
            return ResultadoOperacion.Error("Horario médico inválido.", nameof(CitaMedica.IdHorarioMedico));
        }

        if (item.IdEstadoCita != EstadoCancelada && item.IdEstadoCita != EstadoNoAsistio)
        {
            var disponible = await ValidarDisponibilidadAsync(
                horarioInfo.IdMedico,
                horarioInfo.Fecha,
                horarioInfo.HoraInicio,
                item.IdHorarioMedico,
                excluirIdCita: item.IdCita);

            if (!disponible)
            {
                return ResultadoOperacion.Error(
                    "El médico ya cuenta con otra cita activa en ese horario.",
                    nameof(CitaMedica.IdHorarioMedico));
            }
        }

        item.IdMedico = horarioInfo.IdMedico;
        item.IdEspecialidad = horarioInfo.IdEspecialidad;
        item.FechaCita = horarioInfo.Fecha;
        item.HoraCita = horarioInfo.HoraInicio;

        _context.Entry(item).State = EntityState.Modified;
        try
        {
            await _context.SaveChangesAsync();
            await NotificarActualizacionMedicoAsync(item.IdMedico);
            return ResultadoOperacion.Ok("Cita actualizada.", item.IdCita);
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Error("No se pudo guardar. Verifica duplicados/horarios.");
        }
    }

    public async Task<ResultadoOperacion> EliminarCitaAsync(int idCita)
    {
        var item = await _context.CitasMedicas.FindAsync(idCita);
        if (item is null)
        {
            return ResultadoOperacion.Ok();
        }

        var medicoId = item.IdMedico;
        _context.CitasMedicas.Remove(item);
        try
        {
            await _context.SaveChangesAsync();
            await NotificarActualizacionMedicoAsync(medicoId);
            return ResultadoOperacion.Ok("Cita eliminada.");
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Error("No se pudo eliminar. Puede estar relacionada a historial.");
        }
    }

    public async Task<ResultadoOperacion> CancelarCitaPacienteAsync(int idCita, int idPaciente, string? usuarioAccion)
    {
        var cita = await _context.CitasMedicas
            .FirstOrDefaultAsync(c => c.IdCita == idCita && c.IdPaciente == idPaciente);

        if (cita is null)
        {
            return ResultadoOperacion.Error("NOT_FOUND");
        }

        if (cita.IdEstadoCita == EstadoCancelada)
        {
            return ResultadoOperacion.Error("La cita ya está cancelada.");
        }

        cita.IdEstadoCita = EstadoCancelada;

        _context.HistorialCitas.Add(new HistorialCita
        {
            IdCita = cita.IdCita,
            IdEstadoCita = EstadoCancelada,
            FechaCambio = DateTime.Now,
            Observacion = "Cancelada por el paciente.",
            UsuarioAccion = usuarioAccion
        });

        try
        {
            await _context.SaveChangesAsync();
            await NotificarActualizacionMedicoAsync(cita.IdMedico);
            return ResultadoOperacion.Ok("Cita cancelada.", cita.IdCita);
        }
        catch (DbUpdateException)
        {
            return ResultadoOperacion.Error("No se pudo cancelar la cita.");
        }
    }

    public async Task CargarCombosNuevaCitaAsync(CitaNuevaViewModel vm)
    {
        var pacientes = await _context.Pacientes.AsNoTracking()
            .Include(p => p.Usuario)
            .Where(p => p.Estado && p.Usuario.Estado)
            .OrderBy(p => p.ApellidoPaterno)
            .ThenBy(p => p.Nombres)
            .Select(p => new
            {
                p.IdPaciente,
                Nombre = $"{p.ApellidoPaterno} {p.ApellidoMaterno}, {p.Nombres} ({p.DNI})"
            })
            .ToListAsync();

        var especialidades = await _context.Especialidades.AsNoTracking()
            .Where(e => e.Estado)
            .OrderBy(e => e.Nombre)
            .ToListAsync();

        var medicos = Array.Empty<object>();
        if (vm.IdEspecialidad.HasValue && vm.IdEspecialidad.Value > 0)
        {
            medicos = await _context.Medicos.AsNoTracking()
                .Where(m => m.Estado && m.IdEspecialidad == vm.IdEspecialidad.Value)
                .OrderBy(m => m.ApellidoPaterno)
                .ThenBy(m => m.Nombres)
                .Select(m => new
                {
                    m.IdMedico,
                    Nombre = $"{m.ApellidoPaterno} {m.ApellidoMaterno}, {m.Nombres} (CMP: {m.CMP})"
                })
                .ToArrayAsync();
        }

        var horarios = Array.Empty<object>();
        if (vm.IdMedico.HasValue && vm.IdMedico.Value > 0)
        {
            var baseHorarios = _context.HorariosMedicos.AsNoTracking()
                .Where(h => h.Estado && h.IdMedico == vm.IdMedico.Value && h.Fecha == vm.FechaCita);

            var reservedIds = await _context.CitasMedicas.AsNoTracking()
                .Where(c => c.IdMedico == vm.IdMedico.Value && c.FechaCita == vm.FechaCita &&
                            c.IdEstadoCita != EstadoCancelada && c.IdEstadoCita != EstadoNoAsistio)
                .Select(c => c.IdHorarioMedico)
                .ToListAsync();

            var reservedSet = reservedIds.ToHashSet();

            var horariosList = await baseHorarios
                .OrderBy(h => h.HoraInicio)
                .Select(h => new
                {
                    h.IdHorarioMedico,
                    Nombre = $"{h.HoraInicio:hh\\:mm tt} - {h.HoraFin:hh\\:mm tt}"
                })
                .ToListAsync();

            horarios = horariosList
                .Where(h => !reservedSet.Contains(h.IdHorarioMedico))
                .ToArray();
        }

        vm.Pacientes = new SelectList(pacientes, "IdPaciente", "Nombre", vm.IdPaciente);
        vm.Especialidades = new SelectList(especialidades, nameof(Especialidad.IdEspecialidad), nameof(Especialidad.Nombre), vm.IdEspecialidad);
        vm.Medicos = new SelectList(medicos, "IdMedico", "Nombre", vm.IdMedico);
        vm.Horarios = new SelectList(horarios, "IdHorarioMedico", "Nombre", vm.IdHorarioMedico);
    }

    public async Task<(SelectList Pacientes, SelectList Horarios, SelectList Estados)> ObtenerCombosEdicionAsync(
        int? selectedPaciente = null,
        int? selectedHorario = null,
        int? selectedEstado = null)
    {
        var pacientes = await _context.Pacientes.AsNoTracking()
            .OrderBy(p => p.ApellidoPaterno)
            .ThenBy(p => p.Nombres)
            .Select(p => new
            {
                p.IdPaciente,
                Nombre = $"{p.ApellidoPaterno} {p.ApellidoMaterno}, {p.Nombres} ({p.DNI})"
            })
            .ToListAsync();

        var horarios = await _context.HorariosMedicos.AsNoTracking()
            .Include(h => h.Medico)
            .Include(h => h.Especialidad)
            .OrderBy(h => h.IdHorarioMedico)
            .Select(h => new
            {
                h.IdHorarioMedico,
                Nombre = $"{h.IdHorarioMedico} - {(h.Medico != null ? $"{h.Medico.ApellidoPaterno} {h.Medico.ApellidoMaterno}, {h.Medico.Nombres}" : "Sin médico")} / {(h.Especialidad != null ? h.Especialidad.Nombre : "Sin especialidad")} ({h.Fecha:dd/MM/yyyy} {h.HoraInicio:hh\\:mm tt}-{h.HoraFin:hh\\:mm tt})"
            })
            .ToListAsync();

        var estados = await _context.EstadosCita.AsNoTracking()
            .OrderBy(e => e.IdEstadoCita)
            .ToListAsync();

        return (
            new SelectList(pacientes, "IdPaciente", "Nombre", selectedPaciente),
            new SelectList(horarios, "IdHorarioMedico", "Nombre", selectedHorario),
            new SelectList(estados, nameof(EstadoCita.IdEstadoCita), nameof(EstadoCita.Nombre), selectedEstado)
        );
    }

    private async Task NotificarActualizacionMedicoAsync(int idMedico)
    {
        var group = _hub.Clients?.Group(CitasHub.GroupForMedico(idMedico));
        if (group is not null)
        {
            await group.SendAsync("citasUpdated");
        }
    }
}
