// Explorar: cuadrícula de hangs de 3 en 3.
//   ❌ = no me interesa (la tarjeta se va y ese hang no vuelve a salir)
//   ❤️ = quiero ir (aplica al hang y la tarjeta se va)
//   "Cargar más" = trae las 3 siguientes sin recargar la página
// Sin JavaScript igual funciona: los botones son formularios POST y "Cargar más" es un link.
(function () {
  var grilla = document.getElementById("mazo");
  if (!grilla) return;

  var cuenta = document.getElementById("mazo-cuenta");
  var aviso = document.getElementById("mazo-aviso");
  var vacio = document.getElementById("mazo-vacio");
  var formVolver = document.getElementById("form-volver");
  var cajaMas = document.getElementById("cargar-mas");
  var botonMas = document.getElementById("boton-cargar");

  // Cuántos hangs quedan por ver en total (en pantalla + los que "Cargar más" todavía puede traer)
  var restantes = parseInt(grilla.dataset.total, 10) || 0;

  function enPantalla() { return grilla.querySelectorAll(".carta").length; }

  function mostrarAviso(texto, esError) {
    aviso.textContent = texto; // textContent: el texto del servidor nunca se interpreta como HTML
    aviso.classList.toggle("aviso-rojo", !!esError);
    aviso.hidden = false;
  }

  function actualizar() {
    cuenta.textContent = restantes + (restantes === 1 ? " hang por ver" : " hangs por ver");
    cuenta.hidden = restantes === 0;
    cajaMas.hidden = enPantalla() >= restantes; // ¿quedan hangs que no están en pantalla?
    if (restantes === 0) { vacio.hidden = false; if (formVolver) formVolver.hidden = false; }
    // Si sacaste todas las de la pantalla pero quedan más, las traemos solas
    else if (enPantalla() === 0) botonMas.click();
  }

  // ---------- ❌ y ❤️ ----------
  grilla.addEventListener("submit", function (e) {
    var carta = e.target.closest(".carta");
    if (!carta || carta.classList.contains("saliendo")) { e.preventDefault(); return; }
    e.preventDefault();
    var form = e.target;
    var esSi = form.classList.contains("form-si");

    carta.classList.add("saliendo", esSi ? "sale-der" : "sale-izq");

    // Mandamos el MISMO formulario con fetch. FormData incluye el token antiforgery que puso Razor,
    // y la cabecera X-Requested-With le dice al servidor que responda JSON en vez de redirigir.
    fetch(form.action, {
      method: "POST",
      body: new FormData(form),
      credentials: "same-origin",
      headers: { "X-Requested-With": "fetch" }
    })
      .then(function (r) {
        if (!r.ok) throw new Error("HTTP " + r.status);
        return r.json();
      })
      .then(function (j) {
        if (!j.ok) {
          // El servidor dijo que no (ej. "Ya no hay cupo"): la tarjeta se queda y mostramos por qué
          carta.classList.remove("saliendo", "sale-der", "sale-izq");
          mostrarAviso(j.mensaje, true);
          return;
        }
        // Esperamos a que termine la animación y sacamos la tarjeta: las demás se reacomodan solas
        setTimeout(function () {
          carta.remove();
          restantes = Math.max(0, restantes - 1);
          actualizar();
        }, 300);
        if (esSi) {
          mostrarAviso(j.mensaje, false); // "¡Estás dentro! 🎉" o "Solicitud enviada 💌"
          if (j.confetti && window.lanzarConfetti) window.lanzarConfetti(j.confetti);
        }
        else aviso.hidden = true;
      })
      .catch(function () {
        // No se pudo guardar: la tarjeta vuelve a su lugar
        carta.classList.remove("saliendo", "sale-der", "sale-izq");
        mostrarAviso("No pudimos guardar eso. Revisa tu conexión e inténtalo otra vez.", true);
      });
  });

  // ---------- Cargar más ----------
  botonMas.addEventListener("click", function (e) {
    e.preventDefault();
    if (botonMas.classList.contains("cargando")) return;
    botonMas.classList.add("cargando");
    botonMas.setAttribute("aria-busy", "true");

    // saltar = cuántas hay en pantalla: las descartadas ya no cuentan en el servidor,
    // así que este número es justo el punto donde hay que seguir
    var url = grilla.dataset.masUrl + (grilla.dataset.masUrl.indexOf("?") >= 0 ? "&" : "?") + "saltar=" + enPantalla();

    fetch(url, { credentials: "same-origin" })
      .then(function (r) {
        if (!r.ok) throw new Error("HTTP " + r.status);
        return r.text();
      })
      .then(function (html) {
        // El HTML viene de NUESTRO servidor (Razor ya escapó los textos de los usuarios).
        // Lo convertimos en elementos con un <template> y los pegamos al final de la cuadrícula.
        var plantilla = document.createElement("template");
        plantilla.innerHTML = html;
        var nuevas = plantilla.content.querySelectorAll(".carta");
        nuevas.forEach(function (c) { c.classList.add("recien"); grilla.appendChild(c); });
        if (nuevas.length === 0) restantes = enPantalla(); // ya no había más en el servidor
        actualizar();
        // Llevamos la vista a la primera tarjeta nueva
        if (nuevas[0]) nuevas[0].scrollIntoView({ behavior: "smooth", block: "nearest" });
      })
      .catch(function () {
        mostrarAviso("No pudimos cargar más hangs. Inténtalo otra vez.", true);
      })
      .then(function () {
        botonMas.classList.remove("cargando");
        botonMas.removeAttribute("aria-busy");
      });
  });
})();
