namespace CyberTodo.Services;

/// <summary>
/// Hatırlatma / odak bitişi geldiğinde kullanıcının dikkati nasıl çekilir (saf karar; uygulaması MainWindow'da).
/// Uygulama içi bildirim her zaman gösterilir; buradaki karar yalnızca Windows tarafı içindir.
/// </summary>
public static class AttentionPolicy
{
    /// <param name="visible">Pencere gösteriliyor (küçültülmüş olabilir); tepsiye gizlenmişse false.</param>
    /// <param name="minimized">Görev çubuğuna küçültülmüş.</param>
    /// <param name="active">Kullanıcının o an kullandığı (öndeki) pencere bu.</param>
    /// <returns>
    /// Notify: Windows bildirimi gösterilsin (pencere önde değilse her zaman). Flash: görev çubuğu düğmesi yanıp sönsün
    /// (yalnızca düğme varsa, yani pencere tepside gizli değilse).
    /// </returns>
    public static (bool Notify, bool Flash) Decide(bool visible, bool minimized, bool active)
    {
        bool inFront = visible && !minimized && active;
        return inFront ? (false, false) : (true, visible);
    }
}
