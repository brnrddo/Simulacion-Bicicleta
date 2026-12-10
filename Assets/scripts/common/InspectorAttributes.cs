// ============================================================
// InspectorAttributes.cs
// Atributos para ordenar el Inspector (F4 del plan de parametros). Los lee
// el editor generico SimBiciInspector (Editor/SimBiciInspector.cs); no
// cambian nada en runtime.
//   [Advanced]  calibracion interna: va a la seccion plegada "Avanzado".
//   [ShowIf]    solo se muestra cuando otro campo tiene cierto valor
//               (p. ej. los parametros de un modo de direccion).
//   [AutoRef]   referencia que el componente busca solo si esta vacia: va a
//               la seccion plegada "Referencias".
//   [InspectorButton] en un metodo sin parametros: boton en el Inspector
//               (p. ej. capturar la calibracion del potenciometro).
// [ReadOnly] (ReadOnlyAttribute.cs) sigue marcando lo que escribe el codigo
// o una herramienta.
// ============================================================

using System;

/// <summary>Calibracion interna del modelo: el Inspector la muestra plegada en "Avanzado".</summary>
[AttributeUsage(AttributeTargets.Field)]
public class AdvancedAttribute : Attribute { }

/// <summary>Referencia que se busca sola si esta vacia: el Inspector la muestra plegada en "Referencias".</summary>
[AttributeUsage(AttributeTargets.Field)]
public class AutoRefAttribute : Attribute { }

/// <summary>
/// El campo solo se muestra si el campo hermano <see cref="Field"/> vale uno de <see cref="Values"/>
/// (bool, entero o enum; un enum se compara por su nombre o su valor).
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public class ShowIfAttribute : Attribute
{
    public readonly string Field;
    public readonly object[] Values;
    public ShowIfAttribute(string field, params object[] values)
    {
        Field = field;
        Values = values == null || values.Length == 0 ? new object[] { true } : values;
    }
}

/// <summary>Metodo sin parametros que el Inspector muestra como boton.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class InspectorButtonAttribute : Attribute
{
    public readonly string Label;
    public InspectorButtonAttribute(string label) { Label = label; }
}
