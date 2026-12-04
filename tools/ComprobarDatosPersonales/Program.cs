using System.Text;
using RadarEmpleo.ComprobarDatosPersonales;

// ComprobarDatosPersonales (F13, PR 1): busca datos personales con los patrones genéricos de scripts/datos-personales y
// con la lista privada (DATOS_PERSONALES_PRIVADOS o --privados), que nunca está en el repositorio. Escribe cada hallazgo
// como «archivo:línea · tipo · texto tapado», nunca el dato entero. Todo está en Consola, con sus tests.
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
return Consola.Ejecutar(args, Console.Out, Environment.GetEnvironmentVariable(Consola.VariablePrivados));
