using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Convocatorias.Tests;

public class CicloEvaluaciones
{
    [Fact]
    public async Task Asignar_Responder_Notificar_Calificar_Y_Corregir_Nota()
    {
        using var factory = new ApiFactory();
        using var inspector = factory.Client();
        inspector.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        inspector.DefaultRequestHeaders.Add("Cookie", await factory.Cookie("Inspector"));
        using var usuario = factory.Client();
        usuario.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        usuario.DefaultRequestHeaders.Add("Cookie", await factory.Cookie("Usuario"));
        var target = await factory.WithDb(db => db.Usuarios.Where(u => u.Rol == "Usuario").Select(u => u.IdUsuario).SingleAsync());
        var owner = await factory.WithDb(db => db.Usuarios.Where(u => u.Rol == "Inspector").Select(u => u.IdUsuario).SingleAsync());
        var created = await inspector.PostAsJsonAsync("api/evaluaciones/crear-evaluacion-teorica", new {
            idUsuario = target, preguntas = new[] { new { texto = "Explique el control de calidad.", tipoEvaluacion = true, puntos = 100 } }
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("idEvaluacion").GetInt32();
        var panel = await usuario.GetFromJsonAsync<JsonElement>($"api/evaluados/panel/{target}");
        Assert.Equal(id, panel.GetProperty("evaluaciones")[0].GetProperty("idEvaluacion").GetInt32());
        Assert.Contains("Evaluación asignada", panel.GetProperty("notificaciones").ToString());
        var question = await factory.WithDb(db => db.Preguntas.Where(p => p.IdEvaluacion == id).Select(p => p.IdPregunta).SingleAsync());
        var submitted = await usuario.PostAsJsonAsync("api/respuestas/guardar", new {
            idEvaluacion = id, respuestas = new[] { new { idPregunta = question, textoRespuesta = "Registrar, comprobar y documentar los resultados." } }
        });
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        var received = await inspector.GetFromJsonAsync<JsonElement>($"api/notificaciones/usuario/{owner}");
        Assert.Contains("Evaluación respondida", received.ToString());
        Assert.Contains($"#{id}", received.ToString());
        foreach (var grade in new[] { 85m, 65.5m, 0m, 100m })
        {
            var saved = await inspector.PutAsJsonAsync($"api/evaluacionesteoricass/calificar/{id}", new { nota = grade, recomendaciones = "Prueba de corrección" });
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var detail = await inspector.GetFromJsonAsync<JsonElement>($"api/evaluacionesteoricass/calificar/{id}");
            Assert.Equal(grade, detail.GetProperty("notaActual").GetDecimal());
        }
        foreach (var grade in new[] { -1, 101 })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await inspector.PutAsJsonAsync($"api/evaluacionesteoricass/calificar/{id}", new { nota = grade })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await inspector.PutAsJsonAsync($"api/evaluaciones/{id}", new { nota = grade })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await inspector.PutAsJsonAsync($"api/evaluaciones/{id}", new { nota = 77.25m, recomendaciones = "" })).StatusCode);
        await factory.WithDb(async db => {
            var evaluation = await db.Evaluacions.FindAsync(id);
            Assert.Equal(77.25m, evaluation!.Nota);
            Assert.Equal("Reprobada", evaluation.EstadoEvaluacion);
            Assert.Equal("", evaluation.Recomendaciones);
            Assert.Equal(owner, evaluation.IdAdministrador);
            Assert.True(await db.Notificacions.AnyAsync(n => n.IdUsuarioDestino == target && n.TipoNotificacion == "Calificación actualizada"));
            return true;
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.PutAsJsonAsync($"api/evaluaciones/{id}", new { nota = 100 })).StatusCode);
        using var other = factory.Client();
        other.DefaultRequestHeaders.Add("X-Requested-With", "XMLHttpRequest");
        other.DefaultRequestHeaders.Add("Cookie", await factory.Cookie("Usuario"));
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"api/evaluados/panel/{target}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync("api/respuestas/guardar", new { idEvaluacion = id, respuestas = new[] { new { idPregunta = question, textoRespuesta = "No autorizada" } } })).StatusCode);
    }
}
