// Confetti de pantalla completa cuando tocas "Quiero ir".
//   Hang PÚBLICO -> confetti de colores (entraste directo 🎉)
//   Hang PRIVADO -> confetti lila/morado (solicitud enviada 💌)
// Se dibuja en un <canvas> encima de todo, sin librerías, y se borra solo en ~2 segundos.
// Uso: lanzarConfetti("publico") o lanzarConfetti("privado").
// Después de un POST normal (sin fetch) el servidor deja <body data-confetti="..."> y se lanza al cargar.
(function () {
  var PALETAS = {
    publico: ["#f26b3a", "#6cc3a0", "#fbb03b", "#7f9bd6", "#f7a8e0"],
    privado: ["#8b5cf6", "#b9a3fc", "#6d28d9", "#d6c9fe", "#c084fc"]
  };
  var FORMAS = ["papel", "papel", "circulo", "estrella", "rulo"];
  var DURACION = 2200; // ms en total; los últimos 500 se desvanece

  function azar(min, max) { return min + Math.random() * (max - min); }

  function crearPieza(x, y, angulo, fuerza, colores) {
    return {
      x: x, y: y,
      vx: Math.cos(angulo) * fuerza,
      vy: Math.sin(angulo) * fuerza,
      giro: azar(0, Math.PI * 2),
      vGiro: azar(-0.25, 0.25),
      tam: azar(6, 12),
      color: colores[Math.floor(Math.random() * colores.length)],
      forma: FORMAS[Math.floor(Math.random() * FORMAS.length)],
      balanceo: azar(0, Math.PI * 2)
    };
  }

  function dibujarEstrella(ctx, r) {
    ctx.beginPath();
    for (var i = 0; i < 10; i++) {
      var radio = i % 2 === 0 ? r : r * 0.45;
      var a = (Math.PI / 5) * i - Math.PI / 2;
      ctx.lineTo(Math.cos(a) * radio, Math.sin(a) * radio);
    }
    ctx.closePath();
    ctx.fill();
  }

  function dibujarPieza(ctx, p) {
    ctx.save();
    ctx.translate(p.x, p.y);
    ctx.rotate(p.giro);
    ctx.fillStyle = p.color;
    ctx.strokeStyle = p.color;
    var t = p.tam;
    if (p.forma === "papel") {
      // El "aplastado" con coseno hace que parezca que el papelito da vueltas en el aire
      ctx.scale(1, Math.cos(p.balanceo));
      ctx.fillRect(-t / 2, -t / 4, t, t / 2);
    } else if (p.forma === "circulo") {
      ctx.beginPath();
      ctx.arc(0, 0, t / 2.4, 0, Math.PI * 2);
      ctx.fill();
    } else if (p.forma === "estrella") {
      dibujarEstrella(ctx, t / 1.7);
    } else {
      // Serpentina: una línea ondulada
      ctx.lineWidth = 2.5;
      ctx.lineCap = "round";
      ctx.beginPath();
      for (var i = 0; i <= 12; i++) {
        var px = -t + (i / 12) * t * 2;
        var py = Math.sin(i / 12 * Math.PI * 2 + p.balanceo) * t / 3;
        if (i === 0) ctx.moveTo(px, py); else ctx.lineTo(px, py);
      }
      ctx.stroke();
    }
    ctx.restore();
  }

  window.lanzarConfetti = function (tipo) {
    // Si la persona pidió menos animaciones en su sistema, la respetamos
    if (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches) return;

    var colores = PALETAS[tipo] || PALETAS.publico;
    var lienzo = document.createElement("canvas");
    lienzo.className = "confetti";
    lienzo.setAttribute("aria-hidden", "true");
    document.body.appendChild(lienzo);

    var ctx = lienzo.getContext("2d");
    var dpr = window.devicePixelRatio || 1;
    var ancho = window.innerWidth, alto = window.innerHeight;
    lienzo.width = ancho * dpr;
    lienzo.height = alto * dpr;
    ctx.scale(dpr, dpr);

    // Dos "cañones" en las esquinas de abajo que disparan hacia arriba y al centro,
    // más una lluvia desde arriba para que cubra toda la pantalla.
    var piezas = [];
    var fuerzaBase = Math.max(alto, 500) / 38;
    for (var i = 0; i < 70; i++) {
      piezas.push(crearPieza(0, alto, azar(-Math.PI * 0.45, -Math.PI * 0.2), azar(0.6, 1.1) * fuerzaBase, colores));
      piezas.push(crearPieza(ancho, alto, azar(-Math.PI * 0.8, -Math.PI * 0.55), azar(0.6, 1.1) * fuerzaBase, colores));
    }
    for (var j = 0; j < 60; j++) {
      piezas.push(crearPieza(azar(0, ancho), azar(-alto * 0.3, -10), Math.PI / 2, azar(2, 6), colores));
    }

    var inicio = performance.now();
    function cuadro(ahora) {
      var pasado = ahora - inicio;
      ctx.clearRect(0, 0, ancho, alto);
      ctx.globalAlpha = pasado > DURACION - 500 ? Math.max(0, (DURACION - pasado) / 500) : 1;

      for (var k = 0; k < piezas.length; k++) {
        var p = piezas[k];
        p.vy += 0.35;            // gravedad
        p.vx *= 0.985;           // el aire las frena
        p.vy = Math.min(p.vy, 9);
        p.x += p.vx + Math.sin(p.balanceo) * 0.6;
        p.y += p.vy;
        p.giro += p.vGiro;
        p.balanceo += 0.15;
        dibujarPieza(ctx, p);
      }

      if (pasado < DURACION) requestAnimationFrame(cuadro);
      else lienzo.remove();
    }
    requestAnimationFrame(cuadro);
  };

  // Después de un "Quiero ir" sin fetch (página de Detalle), el servidor nos deja el aviso en el <body>
  var pendiente = document.body && document.body.dataset.confetti;
  if (pendiente) window.lanzarConfetti(pendiente);
})();
