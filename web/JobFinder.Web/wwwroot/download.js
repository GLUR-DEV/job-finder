// Saves a file that the Blazor page streamed over, so the page can catch an error (for example a missing LibreOffice)
// and show it, which a plain download link can't do.
window.downloadFileFromStream = async (fileName, contentStreamReference, contentType) => {
    const buffer = await contentStreamReference.arrayBuffer();
    const url = URL.createObjectURL(new Blob([buffer], { type: contentType || 'application/octet-stream' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
};
