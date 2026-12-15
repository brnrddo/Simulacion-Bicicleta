// ============================================================
// ReadOnlyAttribute.cs
// Marca un campo serializado como solo lectura en el Inspector (se ve gris,
// no se edita). Para valores que escribe el codigo o una herramienta.
// El dibujo esta en Editor/ReadOnlyDrawer.cs.
// ============================================================

using UnityEngine;

public class ReadOnlyAttribute : PropertyAttribute { }
