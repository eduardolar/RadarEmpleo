namespace RadarEmpleo.Domain;

/// <summary>
/// Un trozo de texto de un .docx (CV o carta) con el identificador con el que Claude lo nombra («p12.t2»: el segundo
/// tramo del párrafo 12).
/// </summary>
/// <param name="Id">Identificador del tramo dentro de su documento.</param>
/// <param name="Texto">El texto tal como está en el documento de partida.</param>
/// <param name="Fijo">No se puede cambiar: años, niveles de idioma, correo, teléfono, direcciones web.</param>
/// <param name="Documento">De qué documento es: <see cref="TipoDocumento.CV"/> o <see cref="TipoDocumento.Carta"/>.</param>
public sealed record Tramo(string Id, string Texto, bool Fijo, TipoDocumento Documento = TipoDocumento.CV);

/// <summary>Un texto nuevo para un tramo (<see cref="Tramo.Id"/>).</summary>
public sealed record CambioTramo(string Tramo, string Texto);
