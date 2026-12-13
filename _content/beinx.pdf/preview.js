export function createObjectUrl(bytes) {
    return URL.createObjectURL(new Blob([bytes], { type: "application/pdf" }));
}
