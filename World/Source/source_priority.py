"""Opt-in Darwin priority experiment; default scheduling and numeric inputs unchanged."""
import ctypes,functools,json,os,sys,threading,time
from contextlib import contextmanager
MODE=os.environ.get('EARTH_UNSCRIPTED_SOURCE_QOS','legacy')
if MODE not in ('legacy','user-initiated','user-interactive'):raise ValueError('Unknown source QoS mode')
QOS={'user-initiated':0x19,'user-interactive':0x21}
_lock=threading.Lock()
def receipt(row):
    root=os.environ.get('EARTH_UNSCRIPTED_SOURCE_QOS_EVIDENCE')
    if not root:return
    try:
        from pathlib import Path
        path=Path(root);path.mkdir(parents=True,exist_ok=True)
        with _lock,(path/(str(os.getpid())+'.jsonl')).open('a') as output:output.write(json.dumps(row)+'\n')
    except OSError:pass
@contextmanager
def scope(operation):
    row=dict(operation=operation,pid=os.getpid(),thread=threading.get_native_id(),mode=MODE,nice=os.getpriority(os.PRIO_PROCESS,0) if hasattr(os,'getpriority') else None,applied=False)
    token=None;lib=None;started=time.perf_counter();cpu=time.thread_time()
    try:
        try:
            if MODE!='legacy' and sys.platform=='darwin':
                lib=ctypes.CDLL('/usr/lib/libSystem.B.dylib',use_errno=True)
                lib.pthread_self.restype=ctypes.c_void_p
                lib.pthread_override_qos_class_start_np.argtypes=[ctypes.c_void_p,ctypes.c_uint,ctypes.c_int];lib.pthread_override_qos_class_start_np.restype=ctypes.c_void_p
                lib.pthread_override_qos_class_end_np.argtypes=[ctypes.c_void_p];lib.pthread_override_qos_class_end_np.restype=ctypes.c_int
                ctypes.set_errno(0)
                token=lib.pthread_override_qos_class_start_np(lib.pthread_self(),QOS[MODE],0);row.update(applied=bool(token),errno=ctypes.get_errno(),qos=QOS[MODE])
        except (OSError,AttributeError) as error:row["unavailable"]=str(error)
        receipt(dict(row,event='start'))
        yield
    finally:
        row['releaseResult']=lib.pthread_override_qos_class_end_np(token) if token else None
        row.update(event='end',seconds=time.perf_counter()-started,threadCpuSeconds=time.thread_time()-cpu)
        receipt(row)
def scoped(operation):
    def decorate(function):
        @functools.wraps(function)
        def run(*args,**kwargs):
            with scope(operation):return function(*args,**kwargs)
        return run
    return decorate
