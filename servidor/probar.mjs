// Prueba el servidor con dos jugadores inventados y los borra al final. Uso: node servidor/probar.mjs
import crypto from 'crypto';
const U='https://ftzwzvrzqwgjlbleqyrf.supabase.co/rest/v1/',K='sb_publishable_G1uwQRGbidWmUshUC_KILQ_bqeioKBV';
const h={apikey:K,'Content-Type':'application/json'};let bad=0;
const ok=(n,v,x='')=>{console.log((v?'bien  ':'FALLA ')+n,v?'':x);if(!v)bad++};
const rpc=async(f,b={})=>{const r=await fetch(U+'rpc/'+f,{method:'POST',headers:h,body:JSON.stringify(b)});const t=await r.text();return{s:r.status,t,j:t?JSON.parse(t):null}};
const key=()=>crypto.randomBytes(32).toString('hex');const a=key(),b=key(),n=crypto.randomBytes(3).toString('hex');
const d=(clave,apodo,x={})=>({clave,apodo,puntos:500,rondas:100,bajas:60,muertes:50,cabezas:30,sem_puntos:510,sem_rondas:20,...x});
try{
 let r=await rpc('pp_subir',d(a,'PruebaA'+n));ok('A entra',r.s<300,r.t);
 r=await rpc('pp_subir',d(b,'PruebaB'+n,{puntos:600}));ok('B entra',r.s<300,r.t);
 r=await rpc('pp_ranking',{clave:a});const A=r.j?.find?.(x=>x.apodo=='PruebaA'+n),B=r.j?.find?.(x=>x.apodo=='PruebaB'+n);
 ok('ranking: B delante de A, conectados, y A se reconoce',A?.yo&&!B?.yo&&A.conectado&&B.conectado&&r.j.indexOf(B)<r.j.indexOf(A)&&A.sem_puntos==510,r.t);
 ok('no se filtra clave, huella ni hora',A&&Object.keys(A).join()=='apodo,puntos,rondas,bajas,muertes,cabezas,sem_puntos,sem_rondas,conectado,yo',JSON.stringify(A));
 r=await rpc('pp_subir',d(a,'PruebaA'+n,{puntos:550}));r=await rpc('pp_ranking',{clave:a});ok('A actualiza lo suyo sin duplicarse',r.j.filter(x=>x.apodo=='PruebaA'+n).length==1&&r.j.find(x=>x.yo).puntos==550,r.t);
 r=await rpc('pp_subir',d(a,('pruebab'+n)));ok('A no puede usar el apodo de B',r.s>=400&&/ocupado/.test(r.t),r.t);
 for(const[t,x]of[['más de 1000 puntos',{puntos:5000}],['más cabezas que bajas',{cabezas:99}],['bajas imposibles',{bajas:900}],['menos de 10 rondas',{rondas:5,bajas:1,cabezas:0,muertes:1,sem_rondas:1}],['apodo con código',{apodo:'<b>x</b>'}]]){r=await rpc('pp_subir',d(a,'PruebaA'+n,x));ok('rechaza '+t,r.s>=400,r.t)}
 r=await rpc('pp_subir',d('123','Corta'+n));ok('rechaza clave corta',r.s>=400,r.t);
 for(const[m,q]of[['GET','?select=*'],['POST',''],['PATCH','?puntos=gte.0'],['DELETE','?puntos=gte.0']]){const x=await fetch(U+'jugadores'+q,{method:m,headers:h,body:m=='GET'||m=='DELETE'?undefined:JSON.stringify({puntos:1})});ok(m+' directo a la tabla cerrado',x.status>=400,x.status+await x.text())}
 r=await rpc('pp_salir',{clave:key()});r=await rpc('pp_ranking',{});ok('una clave ajena no borra a nadie',r.j.filter(x=>x.apodo.endsWith(n)).length==2,r.t);
 r=await rpc('pp_aqui',{clave:a});ok('aviso de conectado',r.s<300,r.t);
}finally{await rpc('pp_salir',{clave:a});await rpc('pp_salir',{clave:b});const r=await rpc('pp_ranking',{});ok('los de prueba quedan borrados',Array.isArray(r.j)&&!r.j.some(x=>x.apodo.endsWith(n)),r.t);console.log('jugadores ahora:',r.j?.length)}
console.log(bad?bad+' FALLOS':'TODO BIEN');
