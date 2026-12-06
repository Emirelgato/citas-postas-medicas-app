using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebConsultasMedicas.Models;
using WebConsultasMedicas.Models.Citas;
using WebConsultasMedicas.Services;

namespace WebConsultasMedicas.Controllers;

[Authorize(Roles = "Administrador")]
public class CitaMedicaController : Controller
{
    private readonly ICitaMedicaService _citaService;

    public CitaMedicaController(ICitaMedicaService citaService)
    {
        _citaService = citaService;
    }

    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "Citas médicas";
        var items = await _citaService.ListarCitasRecientesAsync();
        return View(items);
    }

    public async Task<IActionResult> Create(DateOnly? fechaCita, int? idPaciente, int? idEspecialidad, int? idMedico)
    {
        ViewData["Title"] = "Nueva cita";

        var vm = new CitaNuevaViewModel
        {
            FechaCita = fechaCita ?? DateOnly.FromDateTime(DateTime.Today),
            IdPaciente = idPaciente,
            IdEspecialidad = idEspecialidad,
            IdMedico = idMedico
        };

        await _citaService.CargarCombosNuevaCitaAsync(vm);

        if (!vm.IdPaciente.HasValue && vm.Pacientes.Any())
        {
            vm.IdPaciente = vm.Pacientes.Select(i => int.TryParse(i.Value, out var v) ? v : 0).FirstOrDefault(v => v > 0);
            await _citaService.CargarCombosNuevaCitaAsync(vm);
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CitaNuevaViewModel model)
    {
        ViewData["Title"] = "Nueva cita";
        await _citaService.CargarCombosNuevaCitaAsync(model);
        if (!ModelState.IsValid) return View(model);

        var resultado = await _citaService.RegistrarCitaAsync(model);
        if (!resultado.EsExitoso)
        {
            AplicarErrorResultado(resultado);
            return View(model);
        }

        TempData["Success"] = resultado.MensajeExito ?? "Cita registrada (Programada).";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int? id)
    {
        if (id is null) return NotFound();
        var item = await _citaService.ObtenerParaEdicionAsync(id.Value);
        if (item is null) return NotFound();

        ViewData["Title"] = "Editar cita";
        await CargarCombosEdicionViewBagAsync(item.IdPaciente, item.IdHorarioMedico, item.IdEstadoCita);
        return View(item);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, [Bind("IdCita,IdPaciente,IdHorarioMedico,IdEstadoCita,FechaCita,HoraCita,MotivoConsulta,Observacion,FechaRegistro")] CitaMedica item)
    {
        if (id != item.IdCita) return NotFound();

        ViewData["Title"] = "Editar cita";
        await CargarCombosEdicionViewBagAsync(item.IdPaciente, item.IdHorarioMedico, item.IdEstadoCita);

        ModelState.Remove(nameof(CitaMedica.IdMedico));
        ModelState.Remove(nameof(CitaMedica.IdEspecialidad));
        if (!ModelState.IsValid) return View(item);

        var resultado = await _citaService.ActualizarCitaAsync(item);
        if (!resultado.EsExitoso)
        {
            AplicarErrorResultado(resultado);
            return View(item);
        }

        TempData["Success"] = resultado.MensajeExito ?? "Cita actualizada.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Delete(int? id)
    {
        if (id is null) return NotFound();
        var item = await _citaService.ObtenerDetalleAsync(id.Value);
        if (item is null) return NotFound();

        ViewData["Title"] = "Eliminar cita";
        return View(item);
    }

    [HttpPost, ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var resultado = await _citaService.EliminarCitaAsync(id);
        if (resultado.EsExitoso)
        {
            if (!string.IsNullOrWhiteSpace(resultado.MensajeExito))
                TempData["Success"] = resultado.MensajeExito;
        }
        else
        {
            TempData["Error"] = resultado.MensajeError;
        }

        return RedirectToAction(nameof(Index));
    }

    private void AplicarErrorResultado(ResultadoOperacion resultado)
    {
        var mensaje = resultado.MensajeError ?? "No se pudo completar la operación.";
        if (!string.IsNullOrWhiteSpace(resultado.CampoError))
            ModelState.AddModelError(resultado.CampoError, mensaje);
        else
            TempData["Error"] = mensaje;
    }

    private async Task CargarCombosEdicionViewBagAsync(int? selectedPaciente, int? selectedHorario, int? selectedEstado)
    {
        var combos = await _citaService.ObtenerCombosEdicionAsync(selectedPaciente, selectedHorario, selectedEstado);
        ViewBag.Pacientes = combos.Pacientes;
        ViewBag.Horarios = combos.Horarios;
        ViewBag.Estados = combos.Estados;
    }
}
