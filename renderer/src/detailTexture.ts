// The texture of the sharp part of a photo in the live preview, filled tile by tile while the window goes on. It belongs to whoever makes it and not to
// a FrameRenderer: the renderer is made again after every edit, and the part of the photo on screen is still the same.

/** A tile already decoded, with its rows turned over (`imageOrientation: 'flipY'`), as textures are uploaded everywhere here. */
export interface DetailTile {
  image: TexImageSource;
  x: number;
  y: number;
  w: number;
  h: number;
}

export class DetailTexture {
  readonly tex: WebGLTexture;

  constructor(
    private readonly gl: WebGL2RenderingContext,
    readonly width: number,
    readonly height: number,
  ) {
    const tex = gl.createTexture();
    if (!tex) {
      throw new Error('Cannot create a texture');
    }
    this.tex = tex;
    gl.bindTexture(gl.TEXTURE_2D, tex);
    // the smaller copies down to a few pixels: the effects that look further read the whole photo
    gl.texStorage2D(gl.TEXTURE_2D, Math.floor(Math.log2(Math.max(width, height))) + 1, gl.RGBA8, width, height);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
  }

  /** Puts a tile at (x, y) of the part, counted from its top-left corner. */
  put(tile: DetailTile): void {
    const gl = this.gl;
    // not the unit of something a frame being drawn has bound
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, this.tex);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, tile.x, this.height - tile.y - tile.h, gl.RGBA, gl.UNSIGNED_BYTE, tile.image);
  }

  /** Copies from the part drawn before what both share (on the card, nothing is uploaded again); (dx, dy) is where this part starts in the other one. */
  take(from: DetailTexture, dx: number, dy: number): void {
    const gl = this.gl;
    const x = Math.max(0, dx);
    const y = Math.max(0, dy);
    const w = Math.min(from.width, dx + this.width) - x;
    const h = Math.min(from.height, dy + this.height) - y;
    if (w <= 0 || h <= 0) {
      return;
    }
    const fbo = gl.createFramebuffer();
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, fbo);
    gl.framebufferTexture2D(gl.READ_FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, from.tex, 0);
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, this.tex);
    gl.copyTexSubImage2D(gl.TEXTURE_2D, 0, x - dx, this.height - (y - dy) - h, x, from.height - y - h, w, h);
    gl.bindFramebuffer(gl.READ_FRAMEBUFFER, null);
    gl.deleteFramebuffer(fbo);
  }

  /** Every tile is in: makes the smaller copies. */
  finish(): void {
    const gl = this.gl;
    gl.activeTexture(gl.TEXTURE0);
    gl.bindTexture(gl.TEXTURE_2D, this.tex);
    gl.generateMipmap(gl.TEXTURE_2D);
  }

  dispose(): void {
    this.gl.deleteTexture(this.tex);
  }
}
