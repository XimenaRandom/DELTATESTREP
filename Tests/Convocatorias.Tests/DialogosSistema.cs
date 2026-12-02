using DELTATEST.Services;
using Xunit;

namespace Convocatorias.Tests;

public class DialogosSistema
{
    [Fact]
    public async Task Confirmacion_No_Se_Acepta_Antes_De_La_Decision_Y_Cancelar_No_Autoriza()
    {
        var dialogs = new DialogService();
        var decision = dialogs.ConfirmAsync("Eliminar cuenta", "¿Eliminar esta cuenta?");
        Assert.False(decision.IsCompleted);
        Assert.True(dialogs.Current!.Confirmation);
        dialogs.Resolve(dialogs.Current.Id, false);
        Assert.False(await decision);
        Assert.Null(dialogs.Current);
    }

    [Fact]
    public async Task Mensajes_Concurrentes_Se_Muestran_En_Orden_Y_No_Se_Resuelven_Con_Clicks_Antiguos()
    {
        var dialogs = new DialogService();
        var confirmation = dialogs.ConfirmAsync("Eliminar", "Confirmar");
        var first = dialogs.Current!.Id;
        var notice = dialogs.ShowAsync("Operación completada", "Guardado", "success");
        dialogs.Resolve(first, true);
        Assert.True(await confirmation);
        Assert.Equal("Operación completada", dialogs.Current!.Title);
        dialogs.Resolve(first, true);
        Assert.False(notice.IsCompleted);
        dialogs.Resolve(dialogs.Current.Id, true);
        Assert.True(await notice);
        Assert.Null(dialogs.Current);
    }

    [Fact]
    public async Task Navegar_Cancela_La_Confirmacion_Y_Los_Mensajes_Pendientes()
    {
        var dialogs = new DialogService();
        var version = dialogs.NavigationVersion;
        var confirmation = dialogs.ConfirmAsync("Eliminar", "Confirmar");
        var id = dialogs.Current!.Id;
        var notice = dialogs.ShowAsync("Información", "Mensaje pendiente");
        dialogs.CancelAll();
        Assert.False(await confirmation);
        Assert.False(await notice);
        Assert.Null(dialogs.Current);
        Assert.NotEqual(version, dialogs.NavigationVersion);
        dialogs.Resolve(id, true);
        Assert.Null(dialogs.Current);
    }
}
