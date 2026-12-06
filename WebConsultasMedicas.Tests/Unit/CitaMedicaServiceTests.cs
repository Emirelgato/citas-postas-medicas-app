using Microsoft.AspNetCore.SignalR;
using Moq;
using WebConsultasMedicas.Data;
using WebConsultasMedicas.Hubs;
using WebConsultasMedicas.Models;
using WebConsultasMedicas.Models.Citas;
using WebConsultasMedicas.Services;
using WebConsultasMedicas.Tests.TestHelpers;
using Xunit;

namespace WebConsultasMedicas.Tests.Unit;

/// <summary>
/// Pruebas unitarias y de servicio para CitaMedicaService (ACT-04).
/// Validan la regla centralizada ValidarDisponibilidadAsync y el registro de citas
/// tanto desde administración como desde el portal del paciente.
/// </summary>
public class CitaMedicaServiceTests
{
    private static (Mock<IHubContext<CitasHub>> hubMock, Mock<IClientProxy> clientProxyMock) CrearHubMock()
    {
        var clientProxyMock = new Mock<IClientProxy>();
        clientProxyMock
            .Setup(c => c.SendCoreAsync(It.IsAny<string>(), It.IsAny<object?[]>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var clientsMock = new Mock<IHubClients>();
        clientsMock.Setup(c => c.Group(It.IsAny<string>())).Returns(clientProxyMock.Object);

        var hubMock = new Mock<IHubContext<CitasHub>>();
        hubMock.Setup(h => h.Clients).Returns(clientsMock.Object);

        return (hubMock, clientProxyMock);
    }

    private static async Task<(ApplicationDbContext context, HorarioMedico horario, int idPaciente)> CrearEscenarioBaseAsync(
        DateOnly? fecha = null,
        TimeOnly? horaInicio = null)
    {
        var context = DbContextFactory.CreateInMemoryContext();

        var rol = new Rol { IdRol = 2, Nombre = "Paciente", Estado = true };
        var esp = new Especialidad { IdEspecialidad = 1, Nombre = "Medicina General", Estado = true };
        var turno = new Turno { IdTurno = 1, Nombre = "Mañana", HoraInicio = new TimeOnly(8, 0), HoraFin = new TimeOnly(12, 0), Estado = true };
        var estadoProg = new EstadoCita { IdEstadoCita = 1, Nombre = "Programada" };
        var estadoCanc = new EstadoCita { IdEstadoCita = 3, Nombre = "Cancelada" };

        var medico1 = new Medico
        {
            IdMedico = 1,
            IdEspecialidad = 1,
            CMP = "CMP1001",
            Nombres = "Carlos",
            ApellidoPaterno = "Mendoza",
            ApellidoMaterno = "Perez",
            Estado = true
        };
        var medico2 = new Medico
        {
            IdMedico = 2,
            IdEspecialidad = 1,
            CMP = "CMP1002",
            Nombres = "Lucia",
            ApellidoPaterno = "Vega",
            ApellidoMaterno = "Soto",
            Estado = true
        };

        var usuario = new Usuario
        {
            IdUsuario = 10,
            Correo = "paciente@test.local",
            ClaveHash = "hash",
            IdRol = 2,
            Estado = true
        };
        var paciente = new Paciente
        {
            IdPaciente = 1,
            IdUsuario = 10,
            DNI = "71234567",
            Nombres = "Juan",
            ApellidoPaterno = "Rojas",
            ApellidoMaterno = "Diaz",
            FechaNacimiento = new DateOnly(1995, 1, 10),
            Sexo = "M",
            NumeroSIS = "HCLIN00001",
            Estado = true
        };

        var fechaHorario = fecha ?? DateOnly.FromDateTime(DateTime.Today.AddDays(2));
        var hora = horaInicio ?? new TimeOnly(9, 0);

        var horario = new HorarioMedico
        {
            IdHorarioMedico = 100,
            IdMedico = 1,
            IdEspecialidad = 1,
            IdTurno = 1,
            Fecha = fechaHorario,
            HoraInicio = hora,
            HoraFin = hora.AddMinutes(30),
            Estado = true
        };

        context.Roles.Add(rol);
        context.Especialidades.Add(esp);
        context.Turnos.Add(turno);
        context.EstadosCita.AddRange(estadoProg, estadoCanc);
        context.Medicos.AddRange(medico1, medico2);
        context.Usuarios.Add(usuario);
        context.Pacientes.Add(paciente);
        context.HorariosMedicos.Add(horario);
        await context.SaveChangesAsync();

        return (context, horario, paciente.IdPaciente);
    }

    [Fact]
    public async Task ValidarDisponibilidadAsync_SinCitasPrevias_DevuelveTrue()
    {
        var (context, horario, _) = await CrearEscenarioBaseAsync();
        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var disponible = await service.ValidarDisponibilidadAsync(1, horario.Fecha, horario.HoraInicio, horario.IdHorarioMedico);

        Assert.True(disponible);
    }

    [Fact]
    public async Task ValidarDisponibilidadAsync_ConCitaActivaMismoMedicoFechaYHora_DevuelveFalse()
    {
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync();
        context.CitasMedicas.Add(new CitaMedica
        {
            IdPaciente = idPaciente,
            IdMedico = 1,
            IdEspecialidad = 1,
            IdHorarioMedico = horario.IdHorarioMedico,
            IdEstadoCita = 1, // Programada
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio
        });
        await context.SaveChangesAsync();

        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var disponible = await service.ValidarDisponibilidadAsync(1, horario.Fecha, horario.HoraInicio, horario.IdHorarioMedico);

        Assert.False(disponible);
    }

    [Fact]
    public async Task ValidarDisponibilidadAsync_ConCitaCanceladaMismoHorario_DevuelveTrue()
    {
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync();
        context.CitasMedicas.Add(new CitaMedica
        {
            IdPaciente = idPaciente,
            IdMedico = 1,
            IdEspecialidad = 1,
            IdHorarioMedico = horario.IdHorarioMedico,
            IdEstadoCita = 3, // Cancelada: libera el cupo
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio
        });
        await context.SaveChangesAsync();

        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var disponible = await service.ValidarDisponibilidadAsync(1, horario.Fecha, horario.HoraInicio, horario.IdHorarioMedico);

        Assert.True(disponible);
    }

    [Fact]
    public async Task ValidarDisponibilidadAsync_ConCitaEnOtroMedicoMismaFechaYHora_DevuelveTrue()
    {
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync();
        context.CitasMedicas.Add(new CitaMedica
        {
            IdPaciente = idPaciente,
            IdMedico = 2, // Otro médico
            IdEspecialidad = 1,
            IdHorarioMedico = 999,
            IdEstadoCita = 1,
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio
        });
        await context.SaveChangesAsync();

        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var disponible = await service.ValidarDisponibilidadAsync(1, horario.Fecha, horario.HoraInicio, horario.IdHorarioMedico);

        Assert.True(disponible);
    }

    [Fact]
    public async Task RegistrarCitaAsync_HorarioValidoYDisponible_RegistraCitaYNotificaSignalR()
    {
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync();
        var (hubMock, clientProxyMock) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var resultado = await service.RegistrarCitaAsync(new CitaNuevaViewModel
        {
            FechaCita = horario.Fecha,
            IdPaciente = idPaciente,
            IdEspecialidad = 1,
            IdMedico = 1,
            IdHorarioMedico = horario.IdHorarioMedico
        });

        Assert.True(resultado.EsExitoso);
        Assert.Single(context.CitasMedicas);
        clientProxyMock.Verify(
            c => c.SendCoreAsync("citasUpdated", It.IsAny<object?[]>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RegistrarCitaAsync_ConCruceDeHorario_RetornaErrorYNoGuarda()
    {
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync();
        context.CitasMedicas.Add(new CitaMedica
        {
            IdPaciente = 99,
            IdMedico = 1,
            IdEspecialidad = 1,
            IdHorarioMedico = horario.IdHorarioMedico,
            IdEstadoCita = 1,
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio
        });
        await context.SaveChangesAsync();

        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var resultado = await service.RegistrarCitaAsync(new CitaNuevaViewModel
        {
            FechaCita = horario.Fecha,
            IdPaciente = idPaciente,
            IdEspecialidad = 1,
            IdMedico = 1,
            IdHorarioMedico = horario.IdHorarioMedico
        });

        Assert.False(resultado.EsExitoso);
        Assert.Equal(nameof(CitaNuevaViewModel.IdHorarioMedico), resultado.CampoError);
        Assert.Single(context.CitasMedicas);
    }

    [Fact]
    public async Task RegistrarCitaPortalAsync_HorarioExpirado_RetornaError()
    {
        var fechaPasada = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync(fecha: fechaPasada);
        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var resultado = await service.RegistrarCitaPortalAsync(new PortalReservarViewModel
        {
            IdHorarioMedico = horario.IdHorarioMedico,
            FechaCita = fechaPasada,
            HoraCita = horario.HoraInicio
        }, idPaciente);

        Assert.False(resultado.EsExitoso);
        Assert.Empty(context.CitasMedicas);
    }

    [Fact]
    public async Task RegistrarCitaPortalAsync_ConCruceEnHorario_RetornaErrorYNoGuarda()
    {
        var (context, horario, idPaciente) = await CrearEscenarioBaseAsync();
        context.CitasMedicas.Add(new CitaMedica
        {
            IdPaciente = 99,
            IdMedico = 1,
            IdEspecialidad = 1,
            IdHorarioMedico = horario.IdHorarioMedico,
            IdEstadoCita = 1,
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio
        });
        await context.SaveChangesAsync();

        var (hubMock, _) = CrearHubMock();
        var service = new CitaMedicaService(context, hubMock.Object);

        var resultado = await service.RegistrarCitaPortalAsync(new PortalReservarViewModel
        {
            IdHorarioMedico = horario.IdHorarioMedico,
            FechaCita = horario.Fecha,
            HoraCita = horario.HoraInicio
        }, idPaciente);

        Assert.False(resultado.EsExitoso);
        Assert.Single(context.CitasMedicas);
    }
}
