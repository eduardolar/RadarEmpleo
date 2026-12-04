namespace RadarEmpleo.Api.Seguridad;

/// <summary>Por qué endpoint de Kestrel ha llegado la petición.</summary>
public enum CanalPeticion
{
    /// <summary>El endpoint «Local» (5180): el PC de Eduardo.</summary>
    Local,
    /// <summary>El endpoint «Remoto» (5181): el móvil.</summary>
    Remoto,
    /// <summary>
    /// El endpoint «Publico» de la demo: ni el PC ni el móvil, cualquiera desde internet. Como no es <see cref="Local"/>,
    /// nada de lo del PC pasa por él (falla cerrado).
    /// </summary>
    Publico,
    /// <summary>Sin marca: como cualquier canal que no sea <see cref="Local"/>, falla cerrado.</summary>
    Desconocido
}

/// <summary>Decide el canal de una petición y, con él, el <see cref="Domain.Origen"/> de lo que crea.</summary>
public interface IClasificadorCanal
{
    CanalPeticion Canal(HttpContext http);

    /// <summary>Local da <see cref="Domain.Origen.Manual"/>; cualquier otro canal, <see cref="Domain.Origen.Movil"/>.</summary>
    Domain.Origen Origen(HttpContext http) => Canal(http) == CanalPeticion.Local ? Domain.Origen.Manual : Domain.Origen.Movil;
}
