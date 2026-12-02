using System.Net;
using System.Net.Http.Json;
using DELTAAPI.Models;
using DELTAAPI.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Convocatorias.Tests;

public class ProteccionCuentas
{
    private static async Task<HttpClient> Actor(ApiFactory factory, string role)
    {
        var client = factory.Client();
        client.DefaultRequestHeaders.Add("Cookie", await factory.Cookie(role));
        client.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        return client;
    }

    private static Task<int> Cuenta(ApiFactory factory, string role = "Inspector") => factory.WithDb(async db =>
    {
        var user = new Usuario { NombreCompleto = "Inspector de prueba", Ci = Guid.NewGuid().ToString(),
            Contraseña = BCrypt.Net.BCrypt.HashPassword("PruebaSegura123!"), Rol = role, Estado = "Activo",
            TipoEvaluado = "Empleado", PuestoActual = "Analista", PuestoARotar = "Estabilidad", Telefono = "1234567" };
        db.Usuarios.Add(user); await db.SaveChangesAsync(); return user.IdUsuario;
    });

    [Theory]
    [InlineData("Administrador", "Usuario")]
    [InlineData("Inspector", " usuario ")]
    public async Task No_Permite_Degradar_Inspector_Ni_Modifica_Otros_Datos(string actor, string role)
    {
        using var f = new ApiFactory(); using var c = await Actor(f, actor);
        var id = await Cuenta(f);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PutAsJsonAsync($"api/usuarios/{id}", new { rol = role, nombreCompleto = "No guardar" })).StatusCode);
        await f.WithDb(async db => { var u = (await db.Usuarios.FindAsync(id))!;
            Assert.Equal("Inspector", u.Rol); Assert.Equal("Inspector de prueba", u.NombreCompleto); return true; });
        Assert.Equal(HttpStatusCode.NoContent, (await c.PutAsJsonAsync($"api/usuarios/{id}", new { nombreCompleto = "Datos corregidos", rol = "Inspector" })).StatusCode);
        await f.WithDb(async db => { var u = (await db.Usuarios.FindAsync(id))!;
            Assert.Equal("Analista", u.PuestoActual); Assert.Equal("Estabilidad", u.PuestoARotar); Assert.Equal("1234567", u.Telefono); return true; });
    }

    [Theory]
    [InlineData("Inspector")]
    [InlineData("Usuario")]
    public async Task Bloquea_Eliminar_Con_Sesion_Activa_Y_Permite_Tras_Cerrar_Todas(string role)
    {
        using var f = new ApiFactory(); using var admin = await Actor(f, "Administrador");
        var id = await Cuenta(f, role);
        using var first = f.Client(); using var second = f.Client();
        foreach (var c in new[] { first, second }) c.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        foreach (var c in new[] { first, second })
        {
            var login = await c.PostAsJsonAsync("api/auth/login", new { username = await f.WithDb(db => db.Usuarios.Where(u => u.IdUsuario == id).Select(u => u.Ci).SingleAsync()), password = "PruebaSegura123!" });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            c.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").Single(s => s.StartsWith("__Host-DeltaAuth=")).Split(';')[0]);
        }
        // The login itself must protect the account, without requiring a later request.
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"api/usuarios/{id}")).StatusCode);
        var oldCookie = first.DefaultRequestHeaders.GetValues("Cookie").Single();
        Assert.Equal(HttpStatusCode.OK, (await first.PostAsync("api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.DeleteAsync($"api/usuarios/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.PostAsync("api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"api/usuarios/{id}")).StatusCode);
        using var replay = f.Client(); replay.DefaultRequestHeaders.Add("Cookie", oldCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("api/auth/current-user")).StatusCode);
    }

    [Theory]
    [InlineData("Inspector")]
    [InlineData("Administrador")]
    public async Task No_Permite_Desactivarse_Ni_Eliminarse(string role)
    {
        using var f = new ApiFactory(); using var actor = await Actor(f, role);
        Assert.Equal(HttpStatusCode.BadRequest, (await actor.PutAsJsonAsync("api/usuarios/1", new { activo = false })).StatusCode);
        Assert.Equal(role == "Administrador" ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden,
            (await actor.DeleteAsync("api/usuarios/1")).StatusCode);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("estado")]
    [InlineData("rol")]
    public async Task Cambios_De_Acceso_Revocan_Las_Sesiones_Anteriores(string field)
    {
        using var f = new ApiFactory(); using var admin = await Actor(f, "Administrador");
        var id = await Cuenta(f, "Usuario");
        using var user = f.Client(); user.DefaultRequestHeaders.Add("Cookie", f.CookieFor(id, "Usuario"));
        Assert.Equal(HttpStatusCode.OK, (await user.GetAsync("api/auth/current-user")).StatusCode);
        object payload = field switch {
            "password" => new { password = "ClaveNueva123!", confirmPassword = "ClaveNueva123!" },
            "estado" => new { activo = false },
            _ => new { rol = "Inspector" }
        };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"api/usuarios/{id}", payload)).StatusCode);
        Assert.False(f.Services.GetRequiredService<SessionRevocationStore>().HasActiveSession(id));
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("api/auth/current-user")).StatusCode);
    }

    [Theory]
    [InlineData("Inspector")]
    [InlineData("Usuario")]
    public async Task Solo_Administrador_Puede_Eliminar_Cuentas_Sin_Sesion(string role)
    {
        using var f = new ApiFactory(); using var actor = await Actor(f, role);
        var id = await Cuenta(f);
        Assert.Equal(HttpStatusCode.Forbidden, (await actor.DeleteAsync($"api/usuarios/{id}")).StatusCode);
        await f.WithDb(async db => { Assert.NotNull(await db.Usuarios.FindAsync(id)); return true; });
    }

    [Fact]
    public async Task Usuario_No_Se_Eleva_Ni_Edita_Otras_Cuentas_Inspector_No_Edita_Administrador()
    {
        using var f = new ApiFactory(); using var user = await Actor(f, "Usuario");
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync("api/usuarios/1", new { rol = "Inspector" })).StatusCode);
        var id = await Cuenta(f);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync($"api/usuarios/{id}", new { nombreCompleto = "No autorizado" })).StatusCode);
        using var inspector = await Actor(f, "Inspector");
        var admin = await Cuenta(f, "Administrador");
        Assert.Equal(HttpStatusCode.Forbidden, (await inspector.PutAsJsonAsync($"api/usuarios/{admin}", new { nombreCompleto = "No autorizado" })).StatusCode);
    }

    [Fact]
    public void Registro_Respeta_Renovaciones_Expiracion_Y_Revocacion()
    {
        var clock = new Reloj(); var store = new SessionRevocationStore(clock);
        store.Track(1, "sesion", clock.GetUtcNow().AddMinutes(5));
        store.Track(1, "sesion", clock.GetUtcNow().AddMinutes(20));
        store.Track(1, "sesion", clock.GetUtcNow().AddMinutes(1)); // Old parallel request cannot shorten it.
        clock.Now = clock.Now.AddMinutes(6); Assert.True(store.HasActiveSession(1));
        clock.Now = clock.Now.AddMinutes(15); Assert.False(store.HasActiveSession(1));
        store.Track(1, "revocada", clock.Now.AddMinutes(30)); store.Revoke("revocada");
        store.Track(1, "revocada", clock.Now.AddMinutes(30)); Assert.False(store.HasActiveSession(1));
    }

    private sealed class Reloj : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
