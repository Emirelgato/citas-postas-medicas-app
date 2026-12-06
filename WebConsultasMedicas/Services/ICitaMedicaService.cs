using Microsoft.AspNetCore.Mvc.Rendering;
using WebConsultasMedicas.Models;
using WebConsultasMedicas.Models.Citas;

namespace WebConsultasMedicas.Services;

public interface ICitaMedicaService
{
    Task<List<CitaMedica>> ListarCitasRecientesAsync(int limite = 200);
    Task<CitaMedica?> ObtenerParaEdicionAsync(int id);
    Task<CitaMedica?> ObtenerDetalleAsync(int id);

    Task<bool> ValidarDisponibilidadAsync(
        int idMedico,
        DateOnly fechaCita,
        TimeOnly horaCita,
        int? idHorarioMedico = null,
        int? excluirIdCita = null);

    Task<List<HorarioMedico>> ObtenerHorariosDisponiblesPortalAsync(int idMedico);

    Task<ResultadoOperacion> RegistrarCitaAsync(CitaNuevaViewModel model);
    Task<ResultadoOperacion> RegistrarCitaPortalAsync(PortalReservarViewModel model, int idPaciente);
    Task<ResultadoOperacion> ActualizarCitaAsync(CitaMedica item);
    Task<ResultadoOperacion> EliminarCitaAsync(int idCita);
    Task<ResultadoOperacion> CancelarCitaPacienteAsync(int idCita, int idPaciente, string? usuarioAccion);

    Task CargarCombosNuevaCitaAsync(CitaNuevaViewModel vm);
    Task<(SelectList Pacientes, SelectList Horarios, SelectList Estados)> ObtenerCombosEdicionAsync(
        int? selectedPaciente = null,
        int? selectedHorario = null,
        int? selectedEstado = null);
}
