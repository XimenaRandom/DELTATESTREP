namespace DELTAAPI.Models;

public static class EvaluationNotifications
{
    public static void Assigned(DeltaTestContext db, Evaluacion evaluation) =>
        Add(db, evaluation, evaluation.IdEvaluado, "Evaluación asignada",
            $"Se te asignó la evaluación #{evaluation.IdEvaluacion}. Ya puedes responderla desde tu panel.");

    public static void Completed(DeltaTestContext db, Evaluacion evaluation)
    {
        if (evaluation.IdAdministrador is int owner)
            Add(db, evaluation, owner, "Evaluación respondida",
                $"El usuario #{evaluation.IdEvaluado} completó la evaluación #{evaluation.IdEvaluacion}. Está lista para calificar.");
    }

    public static void Graded(DeltaTestContext db, Evaluacion evaluation) =>
        Add(db, evaluation, evaluation.IdEvaluado, "Calificación actualizada",
            $"Tu evaluación #{evaluation.IdEvaluacion} tiene una calificación de {evaluation.Nota:0.##}/100. Revisa el resultado y las recomendaciones.");

    private static void Add(DeltaTestContext db, Evaluacion evaluation, int destination, string type, string message) =>
        db.Notificacions.Add(new Notificacion
        {
            IdEvaluacionNavigation = evaluation, IdAdministrador = evaluation.IdAdministrador,
            IdUsuarioDestino = destination, TipoNotificacion = type, Mensaje = message, FechaEnvio = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified)
        });
}
