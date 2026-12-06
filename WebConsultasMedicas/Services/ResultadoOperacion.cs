namespace WebConsultasMedicas.Services;

public class ResultadoOperacion
{
    public bool EsExitoso { get; init; }
    public string? MensajeError { get; init; }
    public string? CampoError { get; init; }
    public string? MensajeExito { get; init; }
    public int? IdGenerado { get; init; }

    public static ResultadoOperacion Ok(string? mensajeExito = null, int? idGenerado = null) => new()
    {
        EsExitoso = true,
        MensajeExito = mensajeExito,
        IdGenerado = idGenerado
    };

    public static ResultadoOperacion Error(string mensajeError, string? campoError = null) => new()
    {
        EsExitoso = false,
        MensajeError = mensajeError,
        CampoError = campoError
    };
}
