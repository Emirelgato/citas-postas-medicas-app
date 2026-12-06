using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Moq;
using WebConsultasMedicas.Controllers;
using WebConsultasMedicas.Models.Citas;
using WebConsultasMedicas.Services;
using Xunit;

namespace WebConsultasMedicas.Tests.Integration;

/// <summary>
/// Pruebas aisladas de CitaMedicaController usando Moq sobre ICitaMedicaService.
/// Demuestran el desacoplamiento logrado tras aplicar SRP y DIP (ACT-02).
/// </summary>
public class CitaMedicaControllerTests
{
    private static CitaMedicaController CrearController(Mock<ICitaMedicaService> serviceMock)
    {
        var tempDataProvider = Mock.Of<ITempDataProvider>();
        return new CitaMedicaController(serviceMock.Object)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), tempDataProvider)
        };
    }

    [Fact]
    public async Task CreatePost_ServicioExitoso_RedirigeAIndexConMensajeExito()
    {
        var serviceMock = new Mock<ICitaMedicaService>();
        serviceMock.Setup(s => s.CargarCombosNuevaCitaAsync(It.IsAny<CitaNuevaViewModel>()))
            .Returns(Task.CompletedTask);
        serviceMock.Setup(s => s.RegistrarCitaAsync(It.IsAny<CitaNuevaViewModel>()))
            .ReturnsAsync(ResultadoOperacion.Ok("Cita registrada (Programada).", 42));

        var controller = CrearController(serviceMock);
        var model = new CitaNuevaViewModel
        {
            IdPaciente = 1,
            IdEspecialidad = 1,
            IdMedico = 1,
            IdHorarioMedico = 100
        };

        var resultado = await controller.Create(model);

        var redirect = Assert.IsType<RedirectToActionResult>(resultado);
        Assert.Equal(nameof(CitaMedicaController.Index), redirect.ActionName);
        Assert.Equal("Cita registrada (Programada).", controller.TempData["Success"]);
    }

    [Fact]
    public async Task CreatePost_CuandoServicioReportaCruce_DevuelveVistaConErrorEnModelState()
    {
        var serviceMock = new Mock<ICitaMedicaService>();
        serviceMock.Setup(s => s.CargarCombosNuevaCitaAsync(It.IsAny<CitaNuevaViewModel>()))
            .Returns(Task.CompletedTask);
        serviceMock.Setup(s => s.RegistrarCitaAsync(It.IsAny<CitaNuevaViewModel>()))
            .ReturnsAsync(ResultadoOperacion.Error("El médico ya cuenta con una cita activa.", nameof(CitaNuevaViewModel.IdHorarioMedico)));

        var controller = CrearController(serviceMock);
        var model = new CitaNuevaViewModel
        {
            IdPaciente = 1,
            IdEspecialidad = 1,
            IdMedico = 1,
            IdHorarioMedico = 100
        };

        var resultado = await controller.Create(model);

        Assert.IsType<ViewResult>(resultado);
        Assert.False(controller.ModelState.IsValid);
        Assert.True(controller.ModelState.ContainsKey(nameof(CitaNuevaViewModel.IdHorarioMedico)));
    }
}
