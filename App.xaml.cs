using System.Windows;
using AvisoTeams.Servicios;

namespace AvisoTeams;

/// <summary>Arranque de la aplicación: controla que solo haya una abierta y crea el panel.</summary>
public partial class App : Application
{
    private static Mutex? mutexUnico;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Solo puede haber una abierta: si ya lo está, se enseña su ventana y esta se cierra
        EventWaitHandle eventoMostrar = new(false, EventResetMode.AutoReset, "AvisoTeams_Mostrar");
        mutexUnico = new Mutex(true, "AvisoTeams_Unico", out bool bPrimera);
        if (!bPrimera)
        {
            eventoMostrar.Set();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, error) =>
        {
            Registro.FuncionEscribir("Error en el panel: " + error.Exception);
            error.Handled = true;   // que un fallo del panel no apague la escucha
        };

        MainWindow ventana = new();
        ventana.Show();
        new Thread(() =>
        {
            while (true)
            {
                eventoMostrar.WaitOne();
                Dispatcher.BeginInvoke(ventana.FuncionMostrar);
            }
        }) { IsBackground = true }.Start();
    }
}
