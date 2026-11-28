// Vista 3D del pallet (three.js). Scena in centimetri, asse Z verso l'alto come nell'app desktop.
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { LineSegments2 } from 'three/addons/lines/LineSegments2.js';
import { LineSegmentsGeometry } from 'three/addons/lines/LineSegmentsGeometry.js';
import { LineMaterial } from 'three/addons/lines/LineMaterial.js';

let renderer, scene, camera, controls, content, host, dotnet, resizeObserver;
let meshes = [];          // mesh dei pacchi, userData.id = indice nel piano di carico
let fatMaterials = [];    // i materiali delle linee spesse vanno aggiornati al ridimensionamento
let bounds = new THREE.Box3(new THREE.Vector3(0, 0, 0), new THREE.Vector3(120, 80, 165));
let down = null;
const unitBox = new THREE.BoxGeometry(1, 1, 1).translate(0.5, 0.5, 0.5); // angolo minimo nell'origine

export function init(element, dotnetRef) {
    host = element;
    dotnet = dotnetRef;

    renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true });
    renderer.setPixelRatio(window.devicePixelRatio);
    host.appendChild(renderer.domElement);

    scene = new THREE.Scene();
    camera = new THREE.PerspectiveCamera(40, 1, 1, 20000);
    camera.up.set(0, 0, 1);
    camera.position.set(260, -300, 260);
    scene.add(camera);

    // Luce ambiente + luce "frontale" che segue la camera (come la headlight di HelixToolkit).
    scene.add(new THREE.HemisphereLight(0xffffff, 0x8a8a8a, 1.6));
    const head = new THREE.DirectionalLight(0xffffff, 1.4);
    head.position.set(0.3, 0.4, 1);
    camera.add(head);

    const axes = new THREE.AxesHelper(25);
    axes.position.set(-12, -12, 0);
    scene.add(axes);

    content = new THREE.Group();
    scene.add(content);

    controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;
    controls.dampingFactor = 0.12;
    controls.mouseButtons = { LEFT: THREE.MOUSE.ROTATE, MIDDLE: THREE.MOUSE.DOLLY, RIGHT: THREE.MOUSE.PAN };

    renderer.domElement.addEventListener('pointerdown', e => { if (e.button === 0) down = { x: e.clientX, y: e.clientY }; });
    renderer.domElement.addEventListener('pointerup', onPointerUp);
    renderer.domElement.addEventListener('contextmenu', e => e.preventDefault());

    resizeObserver = new ResizeObserver(resize);
    resizeObserver.observe(host);
    resize();

    document.addEventListener('keydown', onKeyDown);
    renderer.setAnimationLoop(() => { controls.update(); renderer.render(scene, camera); });
}

function resize() {
    const w = Math.max(1, host.clientWidth), h = Math.max(1, host.clientHeight);
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
    for (const m of fatMaterials) m.resolution.set(w, h);
}

function onKeyDown(e) {
    if (e.key !== 'Escape') return;
    const tag = document.activeElement?.tagName;
    if (tag === 'INPUT' || tag === 'SELECT' || tag === 'TEXTAREA') return;
    dotnet.invokeMethodAsync('OnEscape');
}

function onPointerUp(e) {
    if (e.button !== 0 || !down) return;
    const moved = Math.hypot(e.clientX - down.x, e.clientY - down.y);
    down = null;
    if (moved > 4) return; // era una rotazione della vista, non un clic
    const rect = renderer.domElement.getBoundingClientRect();
    const ndc = new THREE.Vector2(((e.clientX - rect.left) / rect.width) * 2 - 1, -((e.clientY - rect.top) / rect.height) * 2 + 1);
    const ray = new THREE.Raycaster();
    ray.setFromCamera(ndc, camera);
    // Tutti i pacchi colpiti, dal più vicino: la scelta (attraversare i trasparenti o no) la fa .NET.
    const ids = [...new Set(ray.intersectObjects(meshes, false).map(h => h.object.userData.id))];
    dotnet.invokeMethodAsync('OnBoxClicked', ids);
}

function edgesOf(list) {
    const p = [];
    for (const b of list) {
        const x0 = b.x, y0 = b.y, z0 = b.z, x1 = b.x + b.dx, y1 = b.y + b.dy, z1 = b.z + b.dz;
        const c = [[x0, y0, z0], [x1, y0, z0], [x1, y1, z0], [x0, y1, z0], [x0, y0, z1], [x1, y0, z1], [x1, y1, z1], [x0, y1, z1]];
        for (const i of [0, 1, 1, 2, 2, 3, 3, 0, 4, 5, 5, 6, 6, 7, 7, 4, 0, 4, 1, 5, 2, 6, 3, 7]) p.push(...c[i]);
    }
    return p;
}

function thinLines(list, color, opacity = 1) {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(edgesOf(list), 3));
    return new THREE.LineSegments(g, new THREE.LineBasicMaterial({ color, transparent: opacity < 1, opacity }));
}

function fatLines(list, color, width) {
    const g = new LineSegmentsGeometry().setPositions(edgesOf(list));
    const m = new LineMaterial({ color, linewidth: width, depthTest: false });
    m.resolution.set(host.clientWidth, host.clientHeight);
    fatMaterials.push(m);
    const l = new LineSegments2(g, m);
    l.renderOrder = 10; // sempre visibile, anche dentro la pila
    return l;
}

function clear() {
    content.traverse(o => {
        if (o.geometry && o.geometry !== unitBox) o.geometry.dispose();
        if (o.material) o.material.dispose();
    });
    content.clear();
    meshes = [];
    fatMaterials = [];
}

/**
 * Ridisegna la scena.
 * data = { pallet: {l, w, h, deck}, boxes: [{id, x, y, z, dx, dy, dz, color, faded, selected}], last: id|null, selection: bool }
 */
export function render(data) {
    clear();
    const { l, w, h, deck } = data.pallet;
    bounds = new THREE.Box3(new THREE.Vector3(0, 0, -deck), new THREE.Vector3(l, w, h));

    // Pedana
    const wood = new THREE.Mesh(unitBox, new THREE.MeshLambertMaterial({ color: 0xc89b62 }));
    wood.position.set(0, 0, -deck);
    wood.scale.set(l, w, deck);
    content.add(wood);
    content.add(thinLines([{ x: 0, y: 0, z: -deck, dx: l, dy: w, dz: deck }], 0x6b4a2b));

    // Ingombro massimo consentito
    content.add(thinLines([{ x: 0, y: 0, z: 0, dx: l, dy: w, dz: h }], 0x808080, 0.55));

    const materials = new Map();
    const material = (color, faded) => {
        const key = color + faded;
        if (!materials.has(key)) materials.set(key, faded
            ? new THREE.MeshLambertMaterial({ color, transparent: true, opacity: 0.16, depthWrite: false })
            : new THREE.MeshLambertMaterial({ color, polygonOffset: true, polygonOffsetFactor: 1, polygonOffsetUnits: 1 }));
        return materials.get(key);
    };

    const solid = [], faded = [], selected = [];
    for (const b of data.boxes) {
        const m = new THREE.Mesh(unitBox, material(b.color, b.faded));
        m.position.set(b.x, b.y, b.z);
        m.scale.set(b.dx, b.dy, b.dz);
        m.userData.id = b.id;
        if (b.faded) m.renderOrder = 1;
        content.add(m);
        meshes.push(m);
        (b.selected ? selected : b.faded ? faded : solid).push(b);
    }
    if (solid.length) content.add(data.selection ? fatLines(solid, 0x202020, 2) : thinLines(solid, 0x202020));
    if (faded.length) content.add(thinLines(faded, 0x404040, 0.3));
    if (selected.length) content.add(fatLines(selected, 0xff00a0, 4));

    // Ultimo pacco posato quando si scorre la sequenza
    if (data.last !== null && data.last !== undefined) {
        const b = data.boxes.find(x => x.id === data.last);
        if (b) content.add(fatLines([b], 0xff0000, 3));
    }
}

/** Inquadra il pallet. keepDirection = mantiene l'angolo di vista attuale. */
export function zoomExtents(keepDirection) {
    const center = bounds.getCenter(new THREE.Vector3());
    const radius = bounds.getBoundingSphere(new THREE.Sphere()).radius;
    const dir = keepDirection
        ? camera.position.clone().sub(controls.target).normalize()
        : new THREE.Vector3(0.75, -1, 0.85).normalize();
    const fov = THREE.MathUtils.degToRad(camera.fov);
    const fit = Math.min(fov, 2 * Math.atan(Math.tan(fov / 2) * camera.aspect));
    const dist = radius / Math.sin(fit / 2) * 1.05;
    controls.target.copy(center);
    camera.position.copy(center).addScaledVector(dir, dist);
    camera.updateProjectionMatrix();
}

export function dispose() {
    document.removeEventListener('keydown', onKeyDown);
    resizeObserver?.disconnect();
    renderer?.setAnimationLoop(null);
    clear();
    renderer?.dispose();
}

// ---- Utilità per i file ----

/** Fa scaricare un file di testo. */
export function download(fileName, text, mime) {
    const url = URL.createObjectURL(new Blob([text], { type: mime }));
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export function copyText(text) {
    return navigator.clipboard.writeText(text);
}

export function scrollRowIntoView(id) {
    document.getElementById(id)?.scrollIntoView({ block: 'nearest' });
}
