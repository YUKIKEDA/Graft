namespace Graft.Docs;

/// <summary>
/// Rasterizes an <see cref="AnnotatedScreenshot"/> into a self-contained baked PNG image.
/// </summary>
public interface IAnnotationRenderer
{
    /// <summary>
    /// Renders all annotations and pixel-level redactions from <paramref name="document"/> into PNG bytes.
    /// </summary>
    /// <param name="document">Annotated screenshot document to rasterize.</param>
    /// <returns>Encoded PNG bytes.</returns>
    byte[] RenderPng(AnnotatedScreenshot document);
}
