namespace NetEvolve.Extensions.Hosting.WinForms;

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Unified access to provide windows forms, which can be used to create and manage forms.
/// </summary>
public interface IFormularProvider
{
    /// <summary>
    /// Gets the formular of the specified type.
    /// </summary>
    /// <typeparam name="T">The specified forms.</typeparam>
    /// <returns>The requested form.</returns>
    /// <remarks>
    /// The form is created on the UI thread. It is resolved from the root container, which keeps every transient form
    /// alive until the host is disposed. Use <see cref="GetScopedForm{T}()"/> for transient forms, such as dialogs.
    /// </remarks>
    T GetFormular<T>()
        where T : Form;

    /// <summary>
    /// Gets the formular of the specified type asynchronously.
    /// </summary>
    /// <typeparam name="T">The specified forms.</typeparam>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The requested form.</returns>
    /// <remarks>
    /// The form is created on the UI thread. It is resolved from the root container, which keeps every transient form
    /// alive until the host is disposed. Use <see cref="GetScopedForm{T}()"/> for transient forms, such as dialogs.
    /// </remarks>
    ValueTask<T> GetFormularAsync<T>(CancellationToken cancellationToken = default)
        where T : Form;

    /// <summary>
    /// Gets the main formular.
    /// </summary>
    /// <returns>The requested form.</returns>
    Form GetMainFormular();

    /// <summary>
    /// Gets the main formular asynchronously.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The requested form.</returns>
    ValueTask<Form> GetMainFormularAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the scoped formular of the specified type.
    /// </summary>
    /// <typeparam name="T">The specified forms.</typeparam>
    /// <returns>The requested form.</returns>
    T GetScopedForm<T>()
        where T : Form;

    /// <summary>
    /// Gets the scoped formular of the specified type.
    /// </summary>
    /// <typeparam name="T">The specified forms.</typeparam>
    /// <param name="scope">The scope.</param>
    /// <exception cref="ArgumentNullException">Throws a <see cref="ArgumentNullException"/>, if <paramref name="scope"/> is <see langword="null"/>.</exception>
    /// <returns>The requested form.</returns>
    T GetScopedForm<T>(IServiceScope scope)
        where T : Form;

    /// <summary>
    /// Gets the scoped formular of the specified type asynchronously.
    /// </summary>
    /// <typeparam name="T">The specified forms.</typeparam>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The requested form.</returns>
    ValueTask<T> GetScopedFormAsync<T>(CancellationToken cancellationToken = default)
        where T : Form;

    /// <summary>
    /// Gets the scoped formular of the specified type asynchronously.
    /// </summary>
    /// <typeparam name="T">The specified forms.</typeparam>
    /// <param name="scope">The scope.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentNullException">Throws a <see cref="ArgumentNullException"/>, if <paramref name="scope"/> is <see langword="null"/>.</exception>
    /// <returns>The requested form.</returns>
    ValueTask<T> GetScopedFormAsync<T>(IServiceScope scope, CancellationToken cancellationToken = default)
        where T : Form;
}
