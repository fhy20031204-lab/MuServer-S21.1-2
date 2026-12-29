import io,json
def show(p,keys=None,depth=0):
    d=json.load(io.open(p,encoding='utf-8'))
    print('==',p,'type',type(d))
    if isinstance(d,dict):
        for k,v in d.items():
            if isinstance(v,(int,float,str)): print('  ',k,'=',v)
            elif isinstance(v,list): print('  ',k,'= list len',len(v))
            elif isinstance(v,dict): print('  ',k,'= dict keys',list(v.keys())[:8])
show('index/structure.json')
print()
show('index/dataface_four_source.json')
print()
show('index/sql_surface.json')
print()
show('index/s95_vs_s12.json')
print()
show('index/wz_direction_check.json')
