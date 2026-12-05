// MapTypes — tipos compartidos de las fases 2 y 3 entre el ViewModel y los
// controles de mapa: modos de interacción, línea de perfil y datos del
// gráfico de perfil (con muestras para la línea de diseño).
namespace OG3DDesign.App;

// modos de interacción del mapa (toolbar)
public enum MapMode
{
    Normal,        // zoom/paneo + tooltip hover
    BoundaryNew,   // clic: añadir vértice; clic en el 1.º: cerrar
    BoundaryEdit,  // arrastrar vértice: mover; clic en lado: insertar; clic dcho.: borrar
    DeletePoly,    // clic: vértices del polígono; clic en el 1.º: cerrar y confirmar
    Profile,       // clic en dos puntos: línea de perfil
    Direction,     // clic en dos puntos: dirección de caída → rellena los grados
    Transversal,   // clic en dos puntos: transversal alta→baja → signo + % propuesta
    ZoneNew,       // clic: añadir vértice de zona; clic en el 1.º: cerrar (Z1, Z2…)
}

// qué se pinta en el mapa (petición del usuario, fase 3):
// el survey con puntos, el diseño propuesto como gradiente o el corte/relleno
public enum MapView
{
    Survey,    // puntos del survey coloreados por cota
    Proposed,  // gradiente de la cota del plano propuesto (sin puntos)
    CutFill,   // gradiente rojo/verde de corte y relleno (sin puntos)
}

// línea activa del perfil dibujada sobre el mapa
public class ProfileLineData
{
    public double E0, N0, E1, N1;
}

// datos para el gráfico de perfil (alt = NaN → hueco: sin puntos cerca)
public class ProfileData
{
    public double LenM;
    public double StepM;
    public List<double> Alts = new();
    // posición (este, norte) de cada muestra: para pintar el plano de diseño
    // encima del perfil (fase 3) hay que evaluarlo en cada muestra
    public List<(double e, double n)> Samples = new();
    public double MinAlt, MaxAlt;
    public int Gaps;
}
