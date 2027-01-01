/** Long enough to read a house number, and small enough that ten fit in one request (041 FR-007). */
export const LONGEST_SIDE = 2000;

/**
 * Draws a photo again as a JPG of at most `LONGEST_SIDE` pixels. That also leaves out everything else a phone
 * stores in it, such as where it was taken. Rejects when the browser can't read it as a picture.
 */
export async function shrinkPhoto(file: File): Promise<File> {
  const picture = await createImageBitmap(file, { imageOrientation: 'from-image' });
  try {
    const scale = Math.min(1, LONGEST_SIDE / Math.max(picture.width, picture.height));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(picture.width * scale));
    canvas.height = Math.max(1, Math.round(picture.height * scale));
    const pen = canvas.getContext('2d')!;
    pen.fillStyle = '#fff';   // JPG has no transparency.
    pen.fillRect(0, 0, canvas.width, canvas.height);
    pen.drawImage(picture, 0, 0, canvas.width, canvas.height);
    const blob = await new Promise<Blob | null>(done => canvas.toBlob(done, 'image/jpeg', 0.85));
    if (!blob) throw new Error('The browser could not save the photo.');
    return new File([blob], file.name.replace(/\.[^.]*$/, '') + '.jpg', { type: 'image/jpeg' });
  } finally {
    picture.close();
  }
}
