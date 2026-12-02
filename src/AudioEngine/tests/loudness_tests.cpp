#include "dsp/loudness_leveler.h"
#include <vector>
#include <iostream>
#include <limits>
using namespace wavesync::dsp;
void check(bool ok,const char* msg){if(!ok)throw std::runtime_error(msg);}
int main(){try{
    for(unsigned rate:{8000u,44100u,48000u,96000u}){
        LoudnessLeveler l;std::vector<float>a{.02f,-.1f,1.3f,0},orig=a;
        l.configure(rate,2,false);l.process(a.data(),2);check(a==orig,"exact bypass");
        l.configure(rate,1,true);std::vector<float> quiet(rate,.01f);l.process(quiet.data(),quiet.size());check(quiet.back()==.01f,"quiet unity");
        std::vector<float> loud(rate*5,.4f);l.process(loud.data(),loud.size());
        check(loud.back()>.12f&&loud.back()<.135f,"steady RMS target");
        check(loud[0]>loud.back(),"slow attack");
        std::vector<float> recovery(rate*12,.01f);l.process(recovery.data(),recovery.size());
        check(recovery[0]<recovery.back()&&recovery.back()>.0099f,"slow recovery");
        l.reset();std::vector<float> extreme(rate*5,4.f);l.process(extreme.data(),extreme.size());check(extreme.back()>=1.f&&extreme.back()<1.02f,"attenuation cap");
        l.configure(rate,2,true);std::vector<float> stereo(rate*2);
        for(unsigned i=0;i<rate;++i){stereo[2*i]=.8f;stereo[2*i+1]=-.4f;}
        l.process(stereo.data(),rate);check(std::abs(stereo.back()*2+stereo[stereo.size()-2])<1e-6,"linked channels");
        l.reset();std::vector<float> reset(4,.01f);l.process(reset.data(),2);check(reset[0]==.01f,"reset");
        l.configure(rate,1,true);std::vector<float> p(rate);for(size_t i=0;i<p.size();++i)p[i]=float(std::sin(i*.12));auto q=p;
        l.process(p.data(),p.size());l.reset();l.process(q.data(),53);l.process(q.data()+53,q.size()-53);check(p==q,"block continuity");
        for(size_t i=0;i<p.size();++i)check(std::abs(p[i])<=std::abs(std::sin(i*.12))+1e-6,"never boosts");
        float nan=std::numeric_limits<float>::quiet_NaN();l.process(&nan,1);check(nan==0,"nonfinite");
    }
    std::cout<<"Loudness leveling checks passed\n";
}catch(const std::exception&e){std::cerr<<e.what()<<"\n";return 1;}}
